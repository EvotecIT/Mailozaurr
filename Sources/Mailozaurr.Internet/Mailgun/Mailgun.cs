using Mailozaurr.Definitions;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr;

/// <summary>
/// Simple client for sending emails using the Mailgun API.
/// </summary>
public class MailgunClient : IDisposable {
    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private int _disposed;
    /// <summary>Measures total time spent sending.</summary>
    public readonly Stopwatch Stopwatch;

    private string ApiKey {
        get {
            try {
                return Helpers.CredentialToApiKey(Credentials);
            } catch (ArgumentException ex) {
                throw new InvalidOperationException("Credentials must be a NetworkCredential", ex);
            }
        }
    }
    private string EmailDomain {
        get {
            if (!string.IsNullOrWhiteSpace(Domain)) {
                return Domain!.Trim();
            }
            var address = Helpers.GetEmailAddress(From);
            if (!address.Contains('@')) {
                throw new ArgumentException($"Invalid email address: {address}", nameof(From));
            }
            return address.Split('@')[1];
        }
    }

    /// <summary>Credentials used to authenticate to the API.</summary>
    /// <remarks>Must be <see cref="NetworkCredential"/>.</remarks>
    public ICredentials Credentials { get; set; } = null!;
    /// <summary>Optional explicit Mailgun sending domain. Defaults to the sender address domain.</summary>
    public string? Domain { get; set; }
    /// <summary>Determines how errors are handled.</summary>
    public ActionPreference? ErrorAction { get; set; }

    /// <summary>Primary recipients.</summary>
    public List<object> To { get; set; } = new();
    /// <summary>Carbon copy recipients.</summary>
    public List<object> Cc { get; set; } = new();
    /// <summary>Blind carbon copy recipients.</summary>
    public List<object> Bcc { get; set; } = new();
    /// <summary>The sender address.</summary>
    public object From { get; set; } = null!;
    /// <summary>Reply-to address.</summary>
    public object? ReplyTo { get; set; }
    /// <summary>Message subject.</summary>
    public string? Subject { get; set; }
    /// <summary>Plain text body.</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>HTML body.</summary>
    public string Html { get; set; } = string.Empty;
    /// <summary>File paths to include as attachments.</summary>
    public string[]? Attachment { get; set; }
    /// <summary>File paths to include as inline attachments.</summary>
    public string[]? InlineAttachment { get; set; }
    /// <summary>Structured attachments to include.</summary>
    public List<AttachmentDescriptor>? Attachments { get; set; }
    /// <summary>Structured inline attachments to include.</summary>
    public List<AttachmentDescriptor>? InlineAttachments { get; set; }

    /// <summary>Custom headers to include with the message.</summary>
    public Dictionary<string, string>? Headers { get; set; }
    /// <summary>Message priority propagated as Mailgun message headers.</summary>
    public MessagePriority Priority { get; set; } = MessagePriority.Normal;

    /// <summary>Collector used to store log entries.</summary>
    public LogCollector LogCollector { get; set; } = new();

    /// <summary>
    /// When set, sending is simulated and no Mailgun request is issued.
    /// </summary>
    public bool DryRun { get; set; }
    /// <summary>Number of retry attempts on failure.</summary>
    public int RetryCount { get; set; } = 0;
    /// <summary>Base delay in milliseconds between retries.</summary>
    public int RetryDelayMilliseconds { get; set; } = 0;
    /// <summary>Exponential backoff multiplier for retries.</summary>
    public double RetryDelayBackoff { get; set; } = 1.0;
    /// <summary>Maximum delay in milliseconds between retries. 0 disables capping.</summary>
    public int MaxDelayMilliseconds { get; set; } = 0;
    /// <summary>Jitter window in milliseconds added to retry delay. 0 disables jitter.</summary>
    public int JitterMilliseconds { get; set; } = 0;

    /// <summary>
    /// When set to <c>true</c> the client retries sending even if the
    /// encountered error is not transient.
    /// </summary>
    public bool RetryAlways { get; set; } = false;

    /// <summary>URL of the webhook called after sending.</summary>
    public string? WebhookUrl { get; set; }

    /// <summary>Repository used to persist messages that need retrying.</summary>
    public IPendingMessageRepository? PendingMessageRepository { get; set; }

    /// <summary>The normalized sender email address.</summary>
    public string SentFrom => Helpers.GetEmailAddress(From);
    /// <summary>Comma separated list of recipients.</summary>
    public string SentTo {
        get {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var addresses = new List<string>();
            if (To != null) addresses.AddRange(Helpers.UniqueAddresses(To, seen).Select(Helpers.GetEmailAddress));
            if (Cc != null) addresses.AddRange(Helpers.UniqueAddresses(Cc, seen).Select(Helpers.GetEmailAddress));
            if (Bcc != null) addresses.AddRange(Helpers.UniqueAddresses(Bcc, seen).Select(Helpers.GetEmailAddress));
            return string.Join(",", addresses);
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MailgunClient"/> class.
    /// </summary>
    public MailgunClient() {
        Stopwatch = Stopwatch.StartNew();
        _client = Helpers.SharedHttpClient;
    }

    /// <summary>Initializes a client with an isolated HTTP handler.</summary>
    /// <param name="handler">HTTP handler used for provider requests.</param>
    public MailgunClient(HttpMessageHandler handler) {
        Stopwatch = Stopwatch.StartNew();
        _client = new HttpClient(handler ?? throw new ArgumentNullException(nameof(handler)));
        _ownsClient = true;
    }

    private MimeMessage? _preparedMessage;

    /// <summary>Sends a complete message instead of building one from the properties of this client.</summary>
    /// <param name="message">Message to send.</param>
    /// <exception cref="MessageContentException">The message has no sender or no recipients.</exception>
    public void UseMessage(PreparedMessage message) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        _preparedMessage = message.CreateMessage();
        From = message.Sender!;
        To = _preparedMessage.To.Mailboxes.ToList<object>();
        Cc = _preparedMessage.Cc.Mailboxes.ToList<object>();
        Bcc = _preparedMessage.Bcc.Mailboxes.ToList<object>();
        Subject = _preparedMessage.Subject;
    }

    /// <summary>
    /// Converts an address object into the format required by the Mailgun API.
    /// </summary>
    /// <param name="address">The address object to convert.</param>
    /// <returns>The formatted address string.</returns>
    private static string ConvertAddress(object address) {
        var (email, name) = Helpers.GetEmailAndName(address);
        var emailSafe = email ?? string.Empty;
        return string.IsNullOrWhiteSpace(name) ? emailSafe : $"{name} <{emailSafe}>";
    }

    private static StreamContent CreateStreamContent(string path) {
        var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 8192,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);

        var streamContent = new StreamContent(stream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return streamContent;
    }

    private static StreamContent CreateStreamContent(AttachmentDescriptor descriptor) {
        Stream stream = descriptor.SourcePath is { Length: > 0 } sourcePath
            ? new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 8192,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan)
            : descriptor.OpenContentStream();
        var streamContent = new StreamContent(stream);
        var contentTypeSource = string.IsNullOrWhiteSpace(descriptor.FileName)
            ? descriptor.SourcePath
            : descriptor.FileName;
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(descriptor.ContentType)
                ? MimeTypes.GetMimeType(contentTypeSource ?? string.Empty)
                : descriptor.ContentType);
        if (!string.IsNullOrWhiteSpace(descriptor.ContentId)) {
            streamContent.Headers.TryAddWithoutValidation("Content-ID", descriptor.ContentId);
        }
        return streamContent;
    }

    /// <summary>
    /// Builds the multipart HTTP content used for the Mailgun API request.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel asynchronous operations.</param>
    /// <returns>The constructed multipart content.</returns>
    private Task<MultipartFormDataContent> CreateContentAsync(CancellationToken cancellationToken) {
        if (_preparedMessage != null) return Task.FromResult(MailgunMimeRequest.CreateContent(_preparedMessage));
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(ConvertAddress(From)), "from");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Helpers.UniqueAddresses(To, seen)) content.Add(new StringContent(ConvertAddress(t)), "to");
        foreach (var c in Helpers.UniqueAddresses(Cc, seen)) content.Add(new StringContent(ConvertAddress(c)), "cc");
        foreach (var b in Helpers.UniqueAddresses(Bcc, seen)) content.Add(new StringContent(ConvertAddress(b)), "bcc");
        if (ReplyTo != null) content.Add(new StringContent(ConvertAddress(ReplyTo)), "h:Reply-To");
        if (!string.IsNullOrWhiteSpace(Subject)) content.Add(new StringContent(Subject), "subject");
        if (!string.IsNullOrWhiteSpace(Text)) content.Add(new StringContent(Text), "text");
        if (!string.IsNullOrWhiteSpace(Html)) content.Add(new StringContent(Html), "html");
        if (Priority != MessagePriority.Normal) {
            content.Add(new StringContent(Priority == MessagePriority.High ? "1" : "5"), "h:X-Priority");
            content.Add(new StringContent(Priority == MessagePriority.High ? "high" : "low"), "h:Importance");
        }
        ForEachUniqueAttachment((descriptor, isInline) => {
            var fileName = string.IsNullOrWhiteSpace(descriptor.FileName)
                ? Path.GetFileName(descriptor.SourcePath) ?? "attachment"
                : descriptor.FileName!;
            content.Add(
                CreateStreamContent(descriptor),
                isInline ? "inline" : "attachment",
                fileName);
        });
        if (Headers != null) {
            foreach (var kvp in Headers) {
                content.Add(new StringContent(kvp.Value), $"h:{kvp.Key}");
            }
        }
        return Task.FromResult(content);
    }

    private MimeMessage BuildMimeMessage() {
        if (_preparedMessage != null) return _preparedMessage;
        var smtp = new Smtp {
            From = From,
            To = To,
            Cc = Cc,
            Bcc = Bcc,
            ReplyTo = ReplyTo,
            Subject = Subject ?? string.Empty,
            TextBody = Text,
            HtmlBody = Html,
            Headers = Headers,
            Priority = Priority
        };
        ForEachUniqueAttachment((descriptor, isInline) => {
            var target = isInline
                ? smtp.InlineAttachments ??= new List<AttachmentDescriptor>()
                : smtp.Attachments ??= new List<AttachmentDescriptor>();
            target.Add(descriptor);
        });
        smtp.CreateMessage();
        return smtp.Message;
    }

    private void ForEachUniqueAttachment(Action<AttachmentDescriptor, bool> add) {
        var regularFiles = AttachmentPathIdentity.CreateSet();
        var inlineFiles = AttachmentPathIdentity.CreateSet();
        AddFileAttachments(Attachment, isInline: false, regularFiles, add);
        AddStructuredAttachments(Attachments, isInline: false, regularFiles, add);
        AddFileAttachments(InlineAttachment, isInline: true, inlineFiles, add);
        AddStructuredAttachments(InlineAttachments, isInline: true, inlineFiles, add);
    }

    private static void AddFileAttachments(
        IEnumerable<string>? paths,
        bool isInline,
        HashSet<string> files,
        Action<AttachmentDescriptor, bool> add) {
        if (paths == null) {
            return;
        }

        foreach (var path in paths) {
            AddUniqueAttachment(new FileAttachmentDescriptor(path), isInline, files, add);
        }
    }

    private static void AddStructuredAttachments(
        IEnumerable<AttachmentDescriptor>? attachments,
        bool isInline,
        HashSet<string> files,
        Action<AttachmentDescriptor, bool> add) {
        if (attachments == null) {
            return;
        }

        foreach (var descriptor in attachments) {
            AddUniqueAttachment(descriptor, isInline, files, add);
        }
    }

    private static void AddUniqueAttachment(
        AttachmentDescriptor descriptor,
        bool isInline,
        HashSet<string> files,
        Action<AttachmentDescriptor, bool> add) {
        if (descriptor.SourcePath is { Length: > 0 } sourcePath) {
            var fullPath = Path.GetFullPath(sourcePath);
            if (!AttachmentPathIdentity.Add(files, sourcePath)) {
                return;
            }
            if (descriptor is FileAttachmentDescriptor && !File.Exists(fullPath)) {
                throw new FileNotFoundException(
                    $"Attachment '{sourcePath}' was not found.",
                    fullPath);
            }
        }

        add(descriptor, isInline);
    }

    private async Task<string?> QueuePendingMessageAsync(CancellationToken cancellationToken) {
        if (PendingMessageRepository == null) {
            return null;
        }

        string apiKey;
        string domain;
        try {
            apiKey = ApiKey;
            domain = EmailDomain;
        } catch (Exception ex) {
            LogCollector.LogWarning($"Send-EmailMessage - Failed to capture Mailgun credentials for retry: {ex.Message}");
            return null;
        }

        if (string.IsNullOrEmpty(apiKey)) {
            return null;
        }

        MimeMessage message;
        try {
            message = BuildMimeMessage();
        } catch (Exception ex) {
            LogCollector.LogWarning($"Send-EmailMessage - Failed to serialize Mailgun message for retry: {ex.Message}");
            return null;
        }

        var messageId = string.IsNullOrEmpty(message.MessageId)
            ? MimeKit.Utils.MimeUtils.GenerateMessageId(domain)
            : PreparedMessage.GetQueueId(message)!;

        using var stream = new MemoryStream();
        await message.WriteToAsync(stream, cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var record = new PendingMessageRecord {
            MessageId = messageId,
            MimeMessage = Convert.ToBase64String(stream.ToArray()),
            Timestamp = now,
            NextAttemptAt = now,
            Provider = EmailProvider.Mailgun
        };
        record.ProviderData[MailgunPendingMessageSender.DomainKey] = domain;
        var protector = CredentialProtection.Default;
        record.ProviderData[MailgunPendingMessageSender.ApiKeyProtectedKey] = protector.Protect(apiKey);
        record.ProviderData.Remove(MailgunPendingMessageSender.ApiKeyKey);
        record.ProviderData.Remove(MailgunPendingMessageSender.ApiKeyBase64Key);

        try {
            await PendingMessageRepository.SaveAsync(record, cancellationToken).ConfigureAwait(false);
            return record.MessageId;
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            LogCollector.LogWarning($"Send-EmailMessage - Failed to persist Mailgun pending message: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Sends the email using the Mailgun REST API.
    /// </summary>
    /// <returns>The result of the send operation.</returns>
    public Task<SmtpResult> SendEmailAsync() {
        ThrowIfDisposed();
        return SendEmailAsync(CancellationToken.None);
    }

    /// <summary>
    /// Sends the email using the Mailgun REST API.
    /// </summary>
    /// <returns>The result of the send operation.</returns>
    public async Task<SmtpResult> SendEmailAsync(CancellationToken cancellationToken) {
        try {
            return await SendEmailCoreAsync(cancellationToken).ConfigureAwait(false);
        } finally {
            AttachmentDescriptorLifetime.ReleaseStaging(Attachments, InlineAttachments);
        }
    }

    private async Task<SmtpResult> SendEmailCoreAsync(CancellationToken cancellationToken) {
        ThrowIfDisposed();
        if (DryRun) {
            LogCollector.LogVerbose("Send-EmailMessage - DryRun enabled, skipping Mailgun send.");
            return new SmtpResult(false, EmailAction.Send, SentTo, SentFrom, "MailgunApi", 0, Stopwatch.Elapsed, string.Empty, "Email not sent (WhatIf)");
        }
        var url = _preparedMessage != null
            ? MailgunMimeRequest.GetEndpoint(EmailDomain)
            : new Uri($"https://api.mailgun.net/v3/{EmailDomain}/messages");
        var auth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"api:{ApiKey}"));

        int attempts = 0;
        while (true) {
            try {
                using var content = await CreateContentAsync(cancellationToken).ConfigureAwait(false);
                using var request = new HttpRequestMessage(HttpMethod.Post, url) {
                    Content = content
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", auth);
                AttachmentDescriptorLifetime.MarkSendAttempted(Attachments, InlineAttachments);
                using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                var responseContent = await ProviderResponseParser
                    .ReadContentAsync(response, cancellationToken)
                    .ConfigureAwait(false);
                if (response.IsSuccessStatusCode) {
                    var statusCode = response.StatusCode.ToString();
                    var okResult = new SmtpResult(true, EmailAction.Send, SentTo, SentFrom, "MailgunApi", 0, Stopwatch.Elapsed, statusCode, "") {
                        MessageId = ProviderResponseParser
                            .GetJsonMessageId(responseContent)
                    };
                    await Helpers.PostWebhookAsync(WebhookUrl, okResult, cancellationToken).ConfigureAwait(false);
                    return okResult;
                }
                throw HttpRetryPolicy.CreateFailure(
                    response.StatusCode,
                    responseContent);
            } catch (Exception ex) when (
                ex is HttpRequestException ||
                ex is TaskCanceledException && !cancellationToken.IsCancellationRequested) {
                LogCollector.LogWarning($"Send-EmailMessage - Error during sending using Mailgun: {ex.Message}");
                if (!HttpRetryPolicy.ShouldRetry(
                        ex,
                        attempts,
                        RetryCount,
                        RetryAlways,
                        isKnownTransient: ex is TaskCanceledException)) {
                    var queuedMessageId =
                        await QueuePendingMessageAsync(
                            cancellationToken).ConfigureAwait(false);
                    if (ErrorAction == ActionPreference.Stop) throw;
                    var failResult = new SmtpResult(false, EmailAction.Send, SentTo, SentFrom, "MailgunApi", 0, Stopwatch.Elapsed, "", ex.Message) {
                        MessageId = queuedMessageId,
                        Queued = queuedMessageId != null
                    };
                    HttpRetryPolicy.RecordFailure(failResult, ex);
                    await Helpers.PostWebhookAsync(WebhookUrl, failResult, cancellationToken).ConfigureAwait(false);
                    return failResult;
                }
                await HttpRetryPolicy.DelayAsync(
                    RetryDelayMilliseconds,
                    RetryDelayBackoff,
                    attempts,
                    MaxDelayMilliseconds,
                    JitterMilliseconds,
                    cancellationToken).ConfigureAwait(false);
            }
            attempts++;
        }
    }

    /// <summary>
    /// Releases resources used by the client.
    /// </summary>
    private void ThrowIfDisposed() {
        if (Volatile.Read(ref _disposed) != 0) {
            throw new ObjectDisposedException(nameof(MailgunClient));
        }
    }

    /// <summary>Releases resources used by the client.</summary>
    /// <param name="disposing">When true, disposes managed resources as well.</param>
    protected virtual void Dispose(bool disposing) {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (disposing) AttachmentDescriptorLifetime.ReleaseStaging(Attachments, InlineAttachments);
        if (disposing && _ownsClient) {
            _client.Dispose();
        }
    }

    /// <summary>Finalizer that ensures unmanaged resources are released.</summary>
    ~MailgunClient() => Dispose(false);

    /// <summary>Disposes the client and suppresses finalization.</summary>
    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
