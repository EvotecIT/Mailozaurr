using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mailozaurr;

public sealed partial class JmapApiClient {
    private const string EmailCreationId = "message";
    private const string SubmissionCreationId = "submission";
    private const string ConnectionFailed = "connectionFailed";

    private static readonly HashSet<string> ManagedHeaders = new(StringComparer.OrdinalIgnoreCase) {
        "From", "Sender", "To", "Cc", "Bcc", "Reply-To", "Subject", "Return-Path", "MIME-Version"
    };

    /// <summary>Uploads content as a blob, for example an attachment.</summary>
    /// <param name="content">Content to upload. The caller keeps ownership.</param>
    /// <param name="contentType">MIME type.</param>
    /// <param name="accountId">Account that will use the blob. Defaults to the primary mail account.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<JmapBlob> UploadBlobAsync(
        Stream content,
        string contentType,
        string? accountId = null,
        CancellationToken cancellationToken = default) {
        if (content == null) throw new ArgumentNullException(nameof(content));
        if (!MediaTypeHeaderValue.TryParse(contentType, out var mediaType)) throw new ArgumentException("A valid MIME type is required.", nameof(contentType));
        var context = await ResolveAccountAsync(accountId, JmapCapabilities.Mail, cancellationToken).ConfigureAwait(false);
        if (content.CanSeek && TryGetCoreLimit(context.Session, "maxSizeUpload") is { } maximum && content.Length - content.Position > maximum) {
            throw new JmapApiException("tooLarge", $"The content exceeds the server's advertised {maximum}-byte upload limit.");
        }

        using var request = CreateRequest(HttpMethod.Post, ResolveUploadUrl(context.Session, context.AccountId));
        // StreamContent disposes its stream, which belongs to the caller here.
        request.Content = new StreamContent(new NonDisposingStream(content));
        request.Content.Headers.ContentType = mediaType;
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            throw new JmapApiException("uploadFailed", $"JMAP upload failed ({(int)response.StatusCode}).", response.StatusCode);
        }
        JmapBlob? blob;
        try {
            blob = JsonSerializer.Deserialize(
                await ReadBoundedAsync(response.Content, cancellationToken).ConfigureAwait(false), JmapJsonContext.Default.JmapBlob);
        } catch (JsonException) {
            throw new JmapApiException("invalidResponse", "JMAP returned an invalid upload response.");
        }
        return string.IsNullOrWhiteSpace(blob?.BlobId)
            ? throw new JmapApiException("invalidResponse", "JMAP upload did not return a blob identifier.")
            : blob!;
    }

    /// <summary>Creates a message, submits it with an identity and files it in the Sent mailbox.</summary>
    /// <remarks>
    /// Server and connection failures are returned in the result, which separates messages that were not submitted
    /// from those whose result was lost. A rejected message is removed from the mailbox again. Cancellation throws;
    /// when it happens during submission, the message may have been sent.
    /// </remarks>
    /// <param name="email">Message to send.</param>
    /// <param name="accountId">Account to use. Defaults to the primary submission account.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<JmapSendResult> SendEmailAsync(
        JmapOutgoingEmail email,
        string? accountId = null,
        CancellationToken cancellationToken = default) {
        if (email == null) throw new ArgumentNullException(nameof(email));
        ValidateOutgoing(email);
        var result = new JmapSendResult { Outcome = JmapSendOutcome.Rejected };

        string? sentId;
        try {
            sentId = await CreateOutgoingEmailAsync(email, accountId, result, cancellationToken).ConfigureAwait(false);
        } catch (Exception exception) when (IsServerFailure(exception, cancellationToken)) {
            return Fail(result, exception);
        }

        return await SubmitAndFollowUpAsync(result, sentId, sender: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a complete message as it is and files it in the Sent mailbox.</summary>
    /// <remarks>
    /// The message is imported unchanged and submitted to exactly the recipients given here and the identity's own Bcc.
    /// Results and failures are the same as for <see cref="SendEmailAsync"/>.
    /// </remarks>
    /// <param name="message">Message to send.</param>
    /// <param name="accountId">Account to use. Defaults to the primary submission account.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<JmapSendResult> SendRawEmailAsync(
        JmapRawEmail message,
        string? accountId = null,
        CancellationToken cancellationToken = default) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        if (message.Content.Length == 0) throw new ArgumentException("The message has no content.", nameof(message));
        if (message.Recipients.Count == 0) throw new ArgumentException("At least one recipient is required.", nameof(message));
        foreach (var address in message.Recipients.Concat(new[] { message.Sender })) ValidateAddress(address, nameof(message));
        var result = new JmapSendResult { Outcome = JmapSendOutcome.Rejected, MessageId = message.MessageId };

        string? sentId;
        try {
            sentId = await ImportMessageAsync(message, accountId, result, cancellationToken).ConfigureAwait(false);
        } catch (Exception exception) when (IsServerFailure(exception, cancellationToken)) {
            return Fail(result, exception);
        }
        return await SubmitAndFollowUpAsync(result, sentId, message.Sender, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> ImportMessageAsync(
        JmapRawEmail message, string? requestedAccountId, JmapSendResult result, CancellationToken cancellationToken) {
        var context = await ResolveSubmissionAccountAsync(requestedAccountId, cancellationToken).ConfigureAwait(false);
        var accountId = result.AccountId = context.AccountId;
        var identity = SelectIdentity(await ListIdentitiesAsync(accountId, cancellationToken).ConfigureAwait(false), message.IdentityId, message.Sender);
        result.IdentityId = identity.Id;
        var (initialId, sentId) = await FindSendMailboxesAsync(accountId, cancellationToken).ConfigureAwait(false);
        result.Recipients = message.Recipients.Select(address => address.Trim())
            .Concat(identity.Bcc.Where(address => !string.IsNullOrWhiteSpace(address.Email)).Select(address => address.Email!.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        JmapBlob blob;
        using (var content = new MemoryStream(message.Content, writable: false)) {
            blob = await UploadBlobAsync(content, "message/rfc822", accountId, cancellationToken).ConfigureAwait(false);
        }
        var arguments = WriteJson(writer => {
            writer.WriteStartObject();
            writer.WriteString("accountId", accountId);
            writer.WriteStartObject("emails");
            writer.WriteStartObject(EmailCreationId);
            writer.WriteString("blobId", blob.BlobId);
            WriteTrueMap(writer, "mailboxIds", initialId);
            WriteTrueMap(writer, "keywords", "$draft", "$seen");
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        });
        await CreateEmailAsync("Email/import", arguments, result, cancellationToken).ConfigureAwait(false);
        return sentId;
    }

    /// <summary>Submits the created message, then removes it when rejected or reads its delivery status.</summary>
    private async Task<JmapSendResult> SubmitAndFollowUpAsync(JmapSendResult result, string? sentId, string? sender, CancellationToken cancellationToken) {
        await SubmitAsync(result, sentId, sender, cancellationToken).ConfigureAwait(false);
        if (result.Outcome == JmapSendOutcome.Unconfirmed) return result;
        if (result.Outcome == JmapSendOutcome.Rejected) {
            await RemoveRejectedEmailAsync(result, cancellationToken).ConfigureAwait(false);
        } else if (result.RecipientStatus.Count == 0) {
            await ReadDeliveryStatusAsync(result, cancellationToken).ConfigureAwait(false);
        }
        return result;
    }

    /// <summary>Resolves the account and identity, uploads attachments and creates the message. Returns the Sent mailbox, if any.</summary>
    private async Task<string?> CreateOutgoingEmailAsync(
        JmapOutgoingEmail email, string? requestedAccountId, JmapSendResult result, CancellationToken cancellationToken) {
        var context = await ResolveSubmissionAccountAsync(requestedAccountId, cancellationToken).ConfigureAwait(false);
        var accountId = result.AccountId = context.AccountId;
        var identity = SelectIdentity(await ListIdentitiesAsync(accountId, cancellationToken).ConfigureAwait(false), email.IdentityId, email.From?.Email);
        result.IdentityId = identity.Id;
        var (initialId, sentId) = await FindSendMailboxesAsync(accountId, cancellationToken).ConfigureAwait(false);

        var from = email.From ?? new JmapEmailAddress { Name = identity.Name, Email = identity.Email };
        var bcc = email.Bcc.Concat(identity.Bcc.Where(address => !string.IsNullOrWhiteSpace(address.Email))).ToList();
        var replyTo = email.ReplyTo.Count > 0 ? email.ReplyTo : identity.ReplyTo;
        result.Recipients = email.To.Concat(email.Cc).Concat(bcc)
            .Select(address => address.Email!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        result.MessageId = GetMessageId(email, from.Email!);

        var blobIds = new List<string>();
        foreach (var attachment in email.Attachments) {
            if (!string.IsNullOrWhiteSpace(attachment.BlobId)) {
                blobIds.Add(attachment.BlobId!);
                continue;
            }
            using var content = attachment.OpenContent!();
            blobIds.Add((await UploadBlobAsync(content, attachment.ContentType, accountId, cancellationToken).ConfigureAwait(false)).BlobId!);
        }

        var arguments = WriteJson(writer => {
            writer.WriteStartObject();
            writer.WriteString("accountId", accountId);
            writer.WriteStartObject("create");
            writer.WriteStartObject(EmailCreationId);
            WriteTrueMap(writer, "mailboxIds", initialId);
            WriteTrueMap(writer, "keywords", "$draft", "$seen");
            WriteAddresses(writer, "from", new[] { from });
            WriteAddresses(writer, "to", email.To);
            WriteAddresses(writer, "cc", email.Cc);
            WriteAddresses(writer, "bcc", bcc);
            WriteAddresses(writer, "replyTo", replyTo);
            writer.WriteString("subject", email.Subject ?? string.Empty);
            writer.WriteStartArray("messageId");
            writer.WriteStringValue(result.MessageId);
            writer.WriteEndArray();
            foreach (var header in email.Headers) WriteHeader(writer, header.Key.Trim(), header.Value.Trim());
            WriteBodies(writer, email);
            WriteAttachments(writer, email.Attachments, blobIds);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        });
        await CreateEmailAsync("Email/set", arguments, result, cancellationToken).ConfigureAwait(false);
        return sentId;
    }

    private async Task<(string InitialId, string? SentId)> FindSendMailboxesAsync(string accountId, CancellationToken cancellationToken) {
        var mailboxes = await ListMailboxesAsync(accountId, cancellationToken).ConfigureAwait(false);
        string? FindMailbox(string role) => mailboxes.FirstOrDefault(mailbox =>
            string.Equals(mailbox.Role, role, StringComparison.OrdinalIgnoreCase) && mailbox.MyRights?.MayAddItems != false)?.Id;
        var sentId = FindMailbox("sent");
        return (FindMailbox("drafts") ?? sentId ??
            throw new JmapApiException("mailboxNotFound", "The JMAP account has no writable Drafts or Sent mailbox to create the message in."), sentId);
    }

    /// <summary>Calls Email/set or Email/import and records the identifier of the created message.</summary>
    private async Task CreateEmailAsync(string method, string arguments, JmapSendResult result, CancellationToken cancellationToken) {
        // Listing mailboxes and uploading can take several requests, so use the newest session data.
        var context = await ResolveSubmissionAccountAsync(result.AccountId, cancellationToken).ConfigureAwait(false);
        var response = (await CallCoreAsync(context.Session, method, arguments, allowImplicitResponses: false, cancellationToken).ConfigureAwait(false))[0].Arguments;
        if (TryGetObject(response, "created", EmailCreationId, out var created) &&
            created.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String) {
            result.EmailId = id.GetString();
            return;
        }
        throw new JmapApiException(GetSetError(response, "notCreated", EmailCreationId) ?? "invalidResponse", "JMAP did not create the message.");
    }

    private async Task SubmitAsync(JmapSendResult result, string? sentId, string? sender, CancellationToken cancellationToken) {
        var arguments = WriteJson(writer => {
            writer.WriteStartObject();
            writer.WriteString("accountId", result.AccountId);
            writer.WriteStartObject("create");
            writer.WriteStartObject(SubmissionCreationId);
            writer.WriteString("identityId", result.IdentityId);
            writer.WriteString("emailId", result.EmailId);
            if (sender != null) WriteEnvelope(writer, sender, result.Recipients);
            writer.WriteEndObject();
            writer.WriteEndObject();
            // The server files the message only when it accepts the submission.
            writer.WriteStartObject("onSuccessUpdateEmail");
            writer.WriteStartObject("#" + SubmissionCreationId);
            if (sentId != null) WriteTrueMap(writer, "mailboxIds", sentId);
            WriteTrueMap(writer, "keywords", "$seen");
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        });
        IReadOnlyList<(string Method, JsonElement Arguments)> responses;
        for (var restarted = false; ; restarted = true) {
            var requested = false;
            try {
                var context = await ResolveSubmissionAccountAsync(result.AccountId, cancellationToken).ConfigureAwait(false);
                requested = true;
                responses = await CallCoreAsync(context.Session, "EmailSubmission/set", arguments, allowImplicitResponses: true, cancellationToken).ConfigureAwait(false);
                break;
            } catch (JmapApiException exception) when (!restarted && exception.ErrorType == "sessionStateChanged") {
                // Raised before the request is sent.
            } catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested) {
                Fail(result, exception);
                if (requested && !IsKnownNotProcessed(exception)) SetUnconfirmed(result, result.ErrorType!);
                return;
            }
        }

        var response = responses[0].Arguments;
        if (TryGetObject(response, "created", SubmissionCreationId, out var created)) {
            result.Outcome = JmapSendOutcome.Submitted;
            if (created.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String) result.SubmissionId = id.GetString();
            AddDeliveryStatus(result, created);
            foreach (var implicitResponse in responses.Skip(1)) {
                var error = implicitResponse.Method == "error"
                    ? GetString(implicitResponse.Arguments, "type") ?? "methodError"
                    : result.EmailId == null ? null : GetSetError(implicitResponse.Arguments, "notUpdated", result.EmailId);
                if (error != null) result.FollowUpErrors.Add("The message was sent but could not be moved out of Drafts: " + error);
            }
            return;
        }
        if (TryGetObject(response, "notCreated", SubmissionCreationId, out var rejection)) {
            result.ErrorType = GetString(rejection, "type") ?? "submissionRejected";
            result.IsTransient = IsTransientError(result.ErrorType);
            if (rejection.TryGetProperty("invalidRecipients", out var invalid) && invalid.ValueKind == JsonValueKind.Array) {
                result.RejectedRecipients.AddRange(invalid.EnumerateArray()
                    .Where(address => address.ValueKind == JsonValueKind.String).Select(address => address.GetString()!));
            }
            return;
        }
        SetUnconfirmed(result, "invalidResponse");
    }

    private static void WriteEnvelope(Utf8JsonWriter writer, string sender, IEnumerable<string> recipients) {
        writer.WriteStartObject("envelope");
        writer.WriteStartObject("mailFrom");
        writer.WriteString("email", sender);
        writer.WriteEndObject();
        writer.WriteStartArray("rcptTo");
        foreach (var recipient in recipients) {
            writer.WriteStartObject();
            writer.WriteString("email", recipient);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void SetUnconfirmed(JmapSendResult result, string errorType) {
        result.Outcome = JmapSendOutcome.Unconfirmed;
        result.ErrorType = errorType;
        result.IsTransient = false;
    }

    private async Task RemoveRejectedEmailAsync(JmapSendResult result, CancellationToken cancellationToken) {
        var arguments = WriteJson(writer => {
            writer.WriteStartObject();
            writer.WriteString("accountId", result.AccountId);
            writer.WriteStartArray("destroy");
            writer.WriteStringValue(result.EmailId);
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
        try {
            var context = await ResolveSubmissionAccountAsync(result.AccountId, cancellationToken).ConfigureAwait(false);
            var response = (await CallCoreAsync(context.Session, "Email/set", arguments, allowImplicitResponses: false, cancellationToken).ConfigureAwait(false))[0].Arguments;
            var error = GetSetError(response, "notDestroyed", result.EmailId!);
            if (error != null) result.FollowUpErrors.Add("The rejected message stayed in Drafts: " + error);
        } catch (Exception exception) {
            result.FollowUpErrors.Add("The rejected message may still be in Drafts: " + GetErrorType(exception));
        }
    }

    private async Task ReadDeliveryStatusAsync(JmapSendResult result, CancellationToken cancellationToken) {
        if (result.SubmissionId == null) return;
        var arguments = WriteJson(writer => {
            writer.WriteStartObject();
            writer.WriteString("accountId", result.AccountId);
            writer.WriteStartArray("ids");
            writer.WriteStringValue(result.SubmissionId);
            writer.WriteEndArray();
            writer.WriteStartArray("properties");
            writer.WriteStringValue("deliveryStatus");
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
        try {
            var context = await ResolveSubmissionAccountAsync(result.AccountId, cancellationToken).ConfigureAwait(false);
            var response = (await CallCoreAsync(context.Session, "EmailSubmission/get", arguments, allowImplicitResponses: false, cancellationToken).ConfigureAwait(false))[0].Arguments;
            // Servers may drop finished submissions at once, so an empty list isn't an error.
            if (response.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array) {
                foreach (var submission in list.EnumerateArray()) AddDeliveryStatus(result, submission);
            }
        } catch (Exception exception) {
            // The message is already submitted, so nothing here may look like a failed send.
            result.FollowUpErrors.Add("The delivery status could not be read: " + GetErrorType(exception));
        }
    }

    private async Task<(JmapSessionResource Session, string AccountId)> ResolveSubmissionAccountAsync(string? accountId, CancellationToken cancellationToken) {
        var context = await ResolveAccountAsync(accountId, JmapCapabilities.Submission, cancellationToken).ConfigureAwait(false);
        return context.Session.CanSend(context.AccountId)
            ? context
            : throw new JmapApiException("accountCapabilityMissing", "The selected JMAP account does not allow creating and submitting mail.");
    }

    private static JmapIdentity SelectIdentity(IReadOnlyList<JmapIdentity> identities, string? identityId, string? sender) {
        JmapIdentity? identity;
        if (!string.IsNullOrWhiteSpace(identityId)) {
            identity = identities.FirstOrDefault(candidate => string.Equals(candidate.Id, identityId!.Trim(), StringComparison.Ordinal));
        } else if (sender != null) {
            var address = sender.Trim();
            // RFC 8621 identities can cover a whole domain with "*@example.com".
            var wildcard = "*" + address.Substring(address.LastIndexOf('@'));
            identity = identities.FirstOrDefault(candidate => string.Equals(candidate.Email, address, StringComparison.OrdinalIgnoreCase)) ??
                identities.FirstOrDefault(candidate => string.Equals(candidate.Email, wildcard, StringComparison.OrdinalIgnoreCase));
        } else {
            identity = identities.Count == 1 ? identities[0] : null;
        }
        if (identity == null) {
            throw new JmapApiException("identityNotFound", "No JMAP identity matches the message. Choose an identity or a sender address that has one.");
        }
        if (sender == null && (string.IsNullOrWhiteSpace(identity.Email) || identity.Email!.StartsWith("*", StringComparison.Ordinal))) {
            throw new JmapApiException("senderRequired", "The JMAP identity covers several addresses, so the message needs a sender.");
        }
        return identity;
    }

    // A plain or quoted local part and a domain, with nothing that could start a second address.
    private static readonly Regex SingleAddress = new(
        @"\A(?:[^\s,;:<>()""\\@]+|""(?:[^""\\]|\\.)+"")@[^\s,;:<>()""\\@]+\z", RegexOptions.CultureInvariant);

    private static void ValidateOutgoing(JmapOutgoingEmail email) {
        var recipients = email.To.Concat(email.Cc).Concat(email.Bcc).ToList();
        if (recipients.Count == 0) throw new ArgumentException("At least one recipient is required.", nameof(email));
        foreach (var address in recipients.Concat(email.ReplyTo).Concat(email.From == null ? Array.Empty<JmapEmailAddress>() : new[] { email.From })) {
            ValidateAddress(address?.Email, nameof(email));
            if (HasLineBreak(address!.Name)) throw new ArgumentException("Display names must not contain line breaks.", nameof(email));
        }
        if (HasLineBreak(email.Subject)) throw new ArgumentException("The subject must not contain line breaks.", nameof(email));
        foreach (var header in email.Headers) {
            var name = header.Key.Trim();
            if (name.Length == 0 || name.Any(character => character <= ' ' || character > '~' || character == ':')) {
                throw new ArgumentException($"'{header.Key}' is not a valid header name.", nameof(email));
            }
            if (ManagedHeaders.Contains(name) || name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Resent-", StringComparison.OrdinalIgnoreCase)) {
                throw new ArgumentException($"The '{name}' header has to be set through the message's own properties.", nameof(email));
            }
            if (header.Value == null || header.Value.Any(char.IsControl)) {
                throw new ArgumentException($"The '{name}' header value must not contain control characters.", nameof(email));
            }
        }
        foreach (var attachment in email.Attachments) {
            if (string.IsNullOrWhiteSpace(attachment.BlobId) && attachment.OpenContent == null) {
                throw new ArgumentException("Every attachment needs content or a blob identifier.", nameof(email));
            }
            if (HasLineBreak(attachment.FileName) || HasLineBreak(attachment.ContentId)) {
                throw new ArgumentException("Attachment names and content identifiers must not contain line breaks.", nameof(email));
            }
            if (!MediaTypeHeaderValue.TryParse(attachment.ContentType, out _)) {
                throw new ArgumentException($"'{attachment.ContentType}' is not a valid attachment MIME type.", nameof(email));
            }
        }
    }

    private static void ValidateAddress(string? address, string parameterName) {
        // One plain address each, so a value can't add recipients or pass for another sender's domain.
        var value = address?.Trim() ?? string.Empty;
        if (value.Any(char.IsControl) || !SingleAddress.IsMatch(value)) {
            throw new ArgumentException("Every sender, recipient and reply address must be a single email address.", parameterName);
        }
    }

    private static bool HasLineBreak(string? value) => value != null && value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0;

    // A Message-ID chosen here lets the caller look for the message when the submission result is lost.
    private static string GetMessageId(JmapOutgoingEmail email, string sender) {
        foreach (var header in email.Headers) {
            if (string.Equals(header.Key.Trim(), "Message-ID", StringComparison.OrdinalIgnoreCase)) return header.Value.Trim().Trim('<', '>');
        }
        return Guid.NewGuid().ToString("N") + sender.Trim().Substring(sender.Trim().LastIndexOf('@'));
    }

    private static void WriteHeader(Utf8JsonWriter writer, string name, string value) {
        if (string.Equals(name, "Message-ID", StringComparison.OrdinalIgnoreCase)) return;
        // The raw form is allowed for every header but takes ASCII only. The server encodes the text form.
        if (value.All(character => character < 128)) writer.WriteString("header:" + name + ":asRaw", " " + value);
        else writer.WriteString("header:" + name + ":asText", value);
    }

    private static void WriteBodies(Utf8JsonWriter writer, JmapOutgoingEmail email) {
        bool html = !string.IsNullOrEmpty(email.HtmlBody);
        bool text = !html || !string.IsNullOrEmpty(email.TextBody);
        writer.WriteStartObject("bodyValues");
        if (text) WriteBodyValue(writer, "text", email.TextBody ?? string.Empty);
        if (html) WriteBodyValue(writer, "html", email.HtmlBody!);
        writer.WriteEndObject();
        if (text) WriteBodyPart(writer, "textBody", "text", "text/plain");
        if (html) WriteBodyPart(writer, "htmlBody", "html", "text/html");
    }

    private static void WriteBodyValue(Utf8JsonWriter writer, string partId, string value) {
        writer.WriteStartObject(partId);
        writer.WriteString("value", value);
        writer.WriteEndObject();
    }

    private static void WriteBodyPart(Utf8JsonWriter writer, string property, string partId, string type) {
        writer.WriteStartArray(property);
        writer.WriteStartObject();
        writer.WriteString("partId", partId);
        writer.WriteString("type", type);
        writer.WriteEndObject();
        writer.WriteEndArray();
    }

    private static void WriteAttachments(Utf8JsonWriter writer, IReadOnlyList<JmapOutgoingAttachment> attachments, IReadOnlyList<string> blobIds) {
        if (attachments.Count == 0) return;
        writer.WriteStartArray("attachments");
        for (var index = 0; index < attachments.Count; index++) {
            var attachment = attachments[index];
            writer.WriteStartObject();
            writer.WriteString("blobId", blobIds[index]);
            // JMAP takes the bare type here, without parameters.
            writer.WriteString("type", MediaTypeHeaderValue.Parse(attachment.ContentType).MediaType);
            if (!string.IsNullOrWhiteSpace(attachment.FileName)) writer.WriteString("name", attachment.FileName!.Trim());
            writer.WriteString("disposition", attachment.IsInline ? "inline" : "attachment");
            if (!string.IsNullOrWhiteSpace(attachment.ContentId)) writer.WriteString("cid", attachment.ContentId!.Trim().Trim('<', '>'));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteAddresses(Utf8JsonWriter writer, string property, IReadOnlyCollection<JmapEmailAddress> addresses) {
        if (addresses.Count == 0) return;
        writer.WriteStartArray(property);
        foreach (var address in addresses) {
            writer.WriteStartObject();
            if (!string.IsNullOrWhiteSpace(address.Name)) writer.WriteString("name", address.Name!.Trim());
            writer.WriteString("email", address.Email!.Trim());
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteTrueMap(Utf8JsonWriter writer, string property, params string[] keys) {
        writer.WriteStartObject(property);
        foreach (var key in keys) writer.WriteBoolean(key, true);
        writer.WriteEndObject();
    }

    private static string WriteJson(Action<Utf8JsonWriter> write) {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) write(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void AddDeliveryStatus(JmapSendResult result, JsonElement submission) {
        if (submission.ValueKind != JsonValueKind.Object ||
            !submission.TryGetProperty("deliveryStatus", out var statuses) || statuses.ValueKind != JsonValueKind.Object) return;
        foreach (var status in statuses.EnumerateObject()) {
            var delivered = GetString(status.Value, "delivered");
            result.RecipientStatus.Add(new JmapRecipientStatus {
                Recipient = status.Name,
                Delivered = delivered,
                SmtpReply = GetString(status.Value, "smtpReply")
            });
            if (delivered == "no") result.RejectedRecipients.Add(status.Name);
        }
    }

    private Uri ResolveUploadUrl(JmapSessionResource session, string accountId) {
        var expanded = session.UploadUrl?.Replace("{accountId}", Uri.EscapeDataString(accountId));
        if (!Uri.TryCreate(expanded, UriKind.Absolute, out var uploadUrl)) {
            throw new JmapApiException("invalidSession", "The JMAP Session resource did not contain an absolute upload URL.");
        }
        return ValidateEndpoint(uploadUrl, "upload URL", "crossOriginUploadUrl");
    }

    private static long? TryGetCoreLimit(JmapSessionResource session, string name) =>
        session.Capabilities.TryGetValue(JmapCapabilities.Core, out var core) && core.ValueKind == JsonValueKind.Object &&
        core.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out var limit) && limit > 0 ? limit : null;

    private static bool TryGetObject(JsonElement element, string property, string key, out JsonElement value) {
        value = default;
        return element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(property, out var map) && map.ValueKind == JsonValueKind.Object &&
            map.TryGetProperty(key, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static string? GetSetError(JsonElement response, string property, string key) =>
        TryGetObject(response, property, key, out var error) ? GetString(error, "type") ?? "setError" : null;

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static JmapSendResult Fail(JmapSendResult result, Exception exception) {
        result.ErrorType = GetErrorType(exception);
        result.IsTransient = exception is not JmapApiException jmap || IsTransientError(jmap.ErrorType) ||
            jmap.StatusCode is { } status && ((int)status >= 500 || (int)status is 408 or 429);
        return result;
    }

    private static string GetErrorType(Exception exception) => exception switch {
        JmapApiException jmap => jmap.ErrorType,
        OperationCanceledException => "timeout",
        _ => ConnectionFailed
    };

    private static bool IsTransientError(string errorType) =>
        errorType is "serverUnavailable" or "serverFail" or "rateLimit" or "sessionStateChanged" or "stateChanged" or ConnectionFailed;

    private static bool IsServerFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is JmapApiException or HttpRequestException ||
        exception is OperationCanceledException && !cancellationToken.IsCancellationRequested;

    /// <summary>Whether the server is known to have made no change for the failed request.</summary>
    private static bool IsKnownNotProcessed(Exception exception) =>
        exception is JmapApiException jmap && (
            // RFC 8620 section 3.6.2: every other method error guarantees that nothing changed.
            jmap.IsMethodError ? jmap.ErrorType != "serverPartialFail"
            : jmap.StatusCode is { } status ? (int)status < 500 && (int)status != 408
            : jmap.ErrorType is not ("invalidResponse" or "responseTooLarge" or ConnectionFailed));

    private sealed class NonDisposingStream(Stream inner) : Stream {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
