using Mailozaurr.Definitions;
using System;
using System.Buffers;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Threading;

namespace Mailozaurr;

public partial class Graph {
    /// <summary>Sends the prepared message via the Graph API.</summary>
    public async Task<GraphSmtpResult> SendMessageAsync(CancellationToken cancellationToken = default) {
        return await SendWithFallbackAsync(forceDraft: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a message by first creating a draft and then uploading attachments.</summary>
    public async Task<GraphSmtpResult> SendMessageDraftAsync(CancellationToken cancellationToken = default) {
        return await SendWithFallbackAsync(forceDraft: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GraphSmtpResult> SendWithFallbackAsync(bool forceDraft, CancellationToken cancellationToken) {
        var policy = SendPolicy ?? MailozaurrOptions.DefaultGraphPolicy;
        try {
            var result = await SendMessageCoreAsync(forceDraft, policy, cancellationToken).ConfigureAwait(false);
            return await TrySmtpFallbackAsync(policy, result, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (SuppressSensitiveDiagnostics) {
            throw SafeSendException(ex);
        } finally {
            ReleaseSendStaging();
        }
    }

    /// <summary>
    /// Runs any eligible fallback factory on the caller's thread, where script-backed delegates can access their runspace.
    /// </summary>
    internal GraphSmtpResult SendMessageOnCallingThread(CancellationToken cancellationToken = default) {
        var policy = SendPolicy ?? MailozaurrOptions.DefaultGraphPolicy;
        try {
            var result = Task.Run(() => SendMessageCoreAsync(forceDraft: false, policy, cancellationToken)).GetAwaiter().GetResult();
            var smtp = CreateSmtpFallback(policy, result, cancellationToken);
            return smtp == null ? result : Task.Run(() => SendSmtpFallbackAsync(smtp, result, cancellationToken)).GetAwaiter().GetResult();
        } catch (Exception ex) when (SuppressSensitiveDiagnostics) {
            throw SafeSendException(ex);
        } finally {
            ReleaseSendStaging();
        }
    }

    private void ReleaseSendStaging() =>
        AttachmentDescriptorLifetime.ReleaseStaging(Attachments?.OfType<AttachmentDescriptor>());

    private async Task<GraphSmtpResult> SendMessageCoreAsync(bool forceDraft, GraphSendPolicy? policy, CancellationToken cancellationToken) {
        var stopwatch = StartOperationTimer();
        if (_preparedMessage != null) {
            return await SendPreparedMimeAsync(forceDraft, policy, stopwatch, cancellationToken).ConfigureAwait(false);
        }
        if (DryRun || !forceDraft) {
            CreateMessage();
        }
        if (DryRun) {
            return GraphDryRunResult(stopwatch);
        }
        if (policy?.MaxConcurrency > 0) {
            MicrosoftGraphUtils.MaxConcurrentRequests = policy.MaxConcurrency;
        }
        if (forceDraft || IsLargerAttachment) {
            return await SendPreparedDraftAsync(!forceDraft, policy, stopwatch, cancellationToken).ConfigureAwait(false);
        }

        LogCollector.LogVerbose("Send-EmailMessage - Sending email via Graph API");
        var uri = MicrosoftGraphUtils.BuildGraphUri(GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", MessageContainer.Message.From!.Email.Address, "sendMail"));
        return await SubmitMessageAsync(uri, MessageJson, policy, stopwatch, throwOnFailure: false, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GraphSmtpResult> SendPreparedMimeAsync(bool forceDraft, GraphSendPolicy? policy,
        Stopwatch stopwatch, CancellationToken cancellationToken) {
        if (forceDraft) EnsureNoPreparedMessage("create a draft");
        if (DryRun) return GraphDryRunResult(stopwatch);
        if (policy?.MaxConcurrency > 0) MicrosoftGraphUtils.MaxConcurrentRequests = policy.MaxConcurrency;
        LogCollector.LogVerbose("Send-EmailMessage - Sending the prepared message via Graph API");
        var uri = MicrosoftGraphUtils.BuildGraphUri(GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath("users", Helpers.GetEmailAddress(From!), "sendMail"));
        return await SubmitMessageAsync(uri, PreparedMimeContent, policy, stopwatch, throwOnFailure: false, cancellationToken,
            GraphMimeContent.MediaType).ConfigureAwait(false);
    }

    private async Task<GraphSmtpResult> SendPreparedDraftAsync(bool messagePrepared, GraphSendPolicy? policy,
        Stopwatch stopwatch, CancellationToken cancellationToken) {
        GraphMessage draft;
        try {
            draft = await CreateDraftMessageAsync(messagePrepared, cancellationToken).ConfigureAwait(false);
            await UploadAttachmentsAsync(draft, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            LogGraphFailure("Send-EmailMessage - Error while creating the Graph draft or adding attachments", ex);
            if (ErrorAction == ActionPreference.Stop) throw;
            var failure = CreateGraphFailureResult(stopwatch, ex);
            failure.DeliveryRejected = true;
            await PostGraphWebhookAsync(failure, cancellationToken).ConfigureAwait(false);
            return failure;
        }

        return await SubmitMessageAsync(DraftSendUri(draft), null, policy, stopwatch, throwOnFailure: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a previously created draft message.</summary>
    /// <param name="draftMessage">The draft message to send.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>The result of the send operation.</returns>
    public async Task<GraphSmtpResult> SendDraftMessage(GraphMessage draftMessage, CancellationToken cancellationToken = default) {
        var stopwatch = StartOperationTimer();
        if (DryRun) return GraphDryRunResult(stopwatch);

        try {
            return await SubmitMessageAsync(DraftSendUri(draftMessage), null, null, stopwatch, throwOnFailure: true, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (SuppressSensitiveDiagnostics) {
            throw SafeSendException(ex);
        }
    }

    private string DraftSendUri(GraphMessage draft) => MicrosoftGraphUtils.BuildGraphUri(GraphEndpoint.V1,
        MicrosoftGraphUtils.BuildGraphPath("users", MessageContainer.Message.From!.Email.Address, "messages", draft.Id!, "send"));

    private GraphSmtpResult GraphDryRunResult(Stopwatch stopwatch) {
        LogCollector.LogVerbose("Send-EmailMessage - DryRun enabled, skipping Graph send.");
        return new GraphSmtpResult(false, EmailAction.Send, SentTo, SentFrom, "GraphAPI", 0, stopwatch.Elapsed,
            string.Empty, "Email not sent (WhatIf)");
    }

    private async Task<GraphSmtpResult> SubmitMessageAsync(string uri, string? body, GraphSendPolicy? policy,
        Stopwatch stopwatch, bool throwOnFailure, CancellationToken cancellationToken, string mediaType = "application/json") {
        var maxRetries = throwOnFailure ? 0 : policy?.MaxRetries ?? RetryCount;
        GraphSmtpResult result;
        for (int attempt = 0; ; attempt++) {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            if (body != null) request.Content = new StringContent(body, Encoding.UTF8, mediaType);
            request.Headers.Authorization = new AuthenticationHeaderValue(TokenType, AccessToken);

            try {
                result = await SubmitMessageOnceAsync(request, body != null, stopwatch, cancellationToken).ConfigureAwait(false);
                break;
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                LogGraphFailure("Send-EmailMessage - Error during sending using Graph API", ex);
                bool rejected = GraphRetryHelper.IsUnsubmittedSend(ex);
                bool retryable = rejected && GraphRetryHelper.IsRetryableSendRejection(ex);
                if (rejected && attempt < maxRetries && (RetryAlways || (retryable && (policy?.RetryOnTransient ?? true)))) {
                    await DelayWithBackoffAsync(policy, attempt, (ex as GraphApiException)?.RetryAfter, ex, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                result = CreateGraphFailureResult(stopwatch, ex);
                result.DeliveryRejected = rejected;
                result.DeliveryUnknown = !rejected;
                result.IsTransient = retryable;
                if (result.DeliveryUnknown) {
                    result.Error = string.IsNullOrWhiteSpace(result.Error)
                        ? GraphDeliveryUnknownException.Guidance
                        : $"{GraphDeliveryUnknownException.Guidance} {result.Error}";
                }
                if (throwOnFailure || ErrorAction == ActionPreference.Stop) {
                    if (throwOnFailure) await PostGraphWebhookAsync(result, cancellationToken).ConfigureAwait(false);
                    if (!rejected) throw new GraphDeliveryUnknownException(ex);
                    throw;
                }
                break;
            }
        }

        await PostGraphWebhookAsync(result, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<GraphSmtpResult> SubmitMessageOnceAsync(HttpRequestMessage request, bool hasMessageBody,
        Stopwatch stopwatch, CancellationToken cancellationToken) {
        await WaitForConcurrencyAsync(stopwatch, cancellationToken).ConfigureAwait(false);
        try {
            if (hasMessageBody) {
                AttachmentDescriptorLifetime.MarkSendAttempted(Attachments?.OfType<AttachmentDescriptor>());
            }
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) {
                return new GraphSmtpResult(true, EmailAction.Send, SentTo, SentFrom, "GraphAPI", 0, stopwatch.Elapsed,
                    response.StatusCode.ToString(), string.Empty) { DeliveryAccepted = true };
            }

            var content = await GraphRetryHelper.ReadSendErrorContentAsync(response, _client.Timeout, cancellationToken).ConfigureAwait(false);
            throw new GraphApiException(response.StatusCode, FormatGraphSendError(response.StatusCode, content),
                content, ParseRetryAfter(response));
        } finally {
            MicrosoftGraphUtils.ConcurrencySemaphore.Release();
        }
    }

    /// <summary>
    /// Sends the current message using Microsoft Graph batch requests.
    /// </summary>
    public async Task<GraphSmtpResult> SendMessageBatchAsync(CancellationToken cancellationToken = default) {
        try {
            return await SendMessageBatchCoreAsync(cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (SuppressSensitiveDiagnostics) {
            throw SafeSendException(ex);
        } finally {
            AttachmentDescriptorLifetime.ReleaseStaging(
                Attachments?.OfType<Mailozaurr.Definitions.AttachmentDescriptor>());
        }
    }

    private async Task<GraphSmtpResult> SendMessageBatchCoreAsync(CancellationToken cancellationToken) {
        var operationStopwatch = StartOperationTimer();
        CreateMessage();
        if (DryRun) {
            LogCollector.LogVerbose("Send-EmailMessage - DryRun enabled, skipping Graph batch send.");
            return new GraphSmtpResult(false, EmailAction.Send, SentTo, SentFrom, "GraphAPI", 0, operationStopwatch.Elapsed, string.Empty, "Email not sent (WhatIf)");
        }
        var credential = new GraphCredential {
            ClientId = ApplicationID,
            ClientSecret = ApplicationKey,
            DirectoryId = TenantDomain
        };
        var request = CreateBatchSendRequest();
        if (GetBatchPayloadSize(request) > GraphPayloadLimitBytes) {
            TryRouteConvertedFileAttachmentsThroughUploadSession();
            request = CreateBatchSendRequest();
            TryRouteEligibleAttachments(() => GetBatchPayloadSize(CreateBatchSendRequest()) > GraphPayloadLimitBytes);
            request = CreateBatchSendRequest();
            if (GetBatchPayloadSize(request) > GraphPayloadLimitBytes) {
                throw new InvalidOperationException("The complete serialized Graph batch request exceeds the 4MB payload limit after draft attachments were removed. Reduce the message body, recipients, or headers.");
            }
        }
        if (IsLargerAttachment) {
            LogCollector.LogVerbose("Send-EmailMessage - Serialized request exceeds the Graph batch payload limit; using a draft upload session.");
            if (string.IsNullOrWhiteSpace(AccessToken) || string.IsNullOrWhiteSpace(TokenType)) {
                var connection = await ConnectO365GraphAsync(cancellationToken);
                if (!connection.Status) {
                    return connection;
                }
            }
            var policy = SendPolicy ?? MailozaurrOptions.DefaultGraphPolicy;
            if (policy?.MaxConcurrency > 0) MicrosoftGraphUtils.MaxConcurrentRequests = policy.MaxConcurrency;
            var result = await SendPreparedDraftAsync(messagePrepared: true, policy, operationStopwatch, cancellationToken).ConfigureAwait(false);
            return await TrySmtpFallbackAsync(policy, result, cancellationToken).ConfigureAwait(false);
        }
        AttachmentDescriptorLifetime.MarkSendAttempted(Attachments?.OfType<AttachmentDescriptor>());
        var token = await MicrosoftGraphUtils.ConnectO365GraphAsync(credential, credential.DirectoryId,
            "https://graph.microsoft.com", cancellationToken).ConfigureAwait(false);
        IReadOnlyList<GraphBatchResult> results;
        try {
            results = await MicrosoftGraphUtils.SendAuthorizedBatchAsync(token, new[] { request }, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (!cancellationToken.IsCancellationRequested && !GraphRetryHelper.IsUnsubmittedSend(ex)) {
            throw new GraphDeliveryUnknownException(ex);
        }
        var response = results.FirstOrDefault(item => item.Id == request.Id);
        var success = response != null && response.Status >= 200 && response.Status < 300;
        if (!success) {
            var failure = CreateGraphFailureResult(operationStopwatch, response?.Body.ToString(),
                response?.Status.ToString() ?? string.Empty, response?.Body.ToString(),
                response == null ? null : (HttpStatusCode?)response.Status);
            failure.DeliveryRejected = response != null && GraphRetryHelper.IsSendRejection((HttpStatusCode)response.Status);
            failure.DeliveryUnknown = !failure.DeliveryRejected;
            if (failure.DeliveryUnknown) {
                failure.Error = $"{GraphDeliveryUnknownException.Guidance} {failure.Error}".TrimEnd();
            }
            return failure;
        }
        return new GraphSmtpResult(
            true,
            EmailAction.Send,
            SentTo,
            SentFrom,
            "GraphAPI",
            0,
            operationStopwatch.Elapsed,
            response?.Status.ToString() ?? string.Empty,
            string.Empty) { DeliveryAccepted = true };
    }

    private GraphSmtpResult CreateGraphFailureResult(Stopwatch operationStopwatch,
        string? error, string? outputMessage = null, string? structuredError = null,
        HttpStatusCode? statusCode = null, EmailAction emailAction = EmailAction.Send) {
        if (SuppressSensitiveDiagnostics) {
            error = SafeSendFailure;
            outputMessage = string.Empty;
            structuredError = SafeSendFailure;
        }
        return new GraphSmtpResult(false, emailAction, SentTo, SentFrom, "GraphAPI", 0, operationStopwatch.Elapsed,
            outputMessage ?? string.Empty, error) {
            GraphError = GraphApiErrorParser.Parse(structuredError ?? error, statusCode)
        };
    }

    private GraphSmtpResult CreateGraphFailureResult(Stopwatch operationStopwatch,
        Exception? exception) {
        var graphException = exception as GraphApiException;
        return CreateGraphFailureResult(operationStopwatch, exception?.Message,
            structuredError: graphException?.ResponseContent,
            statusCode: graphException?.StatusCode);
    }

    private string FormatGraphSendError(HttpStatusCode statusCode, string responseContent) {
        if (SuppressSensitiveDiagnostics) return $"{SafeSendFailure} HTTP {(int)statusCode}.";
        var error = GraphApiErrorParser.Parse(responseContent, statusCode)?.Error;
        var detail = error == null
            ? responseContent
            : string.Join(": ", new[] { error.Code, error.Message }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var requestId = error?.InnerError?.RequestId;
        var message = $"Graph send failed (HTTP {(int)statusCode} {statusCode})";
        if (!string.IsNullOrWhiteSpace(detail)) {
            message += $": {detail}";
        }
        if (!string.IsNullOrWhiteSpace(requestId)) {
            message += $" (request ID: {requestId})";
        }
        return message;
    }

    private GraphBatchRequest CreateBatchSendRequest() {
        var bodyObj = JsonSerializer.Deserialize(MessageJson, MailozaurrJsonContext.Default.JsonElement);
        return new GraphBatchRequest {
            Id = "1",
            Method = GraphHttpMethod.POST,
            Url = MicrosoftGraphUtils.BuildGraphPath(
                "users",
                MessageContainer.Message.From!.Email.Address,
                "sendMail"),
            Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
            Body = bodyObj
        };
    }

    private static int GetBatchPayloadSize(GraphBatchRequest request) {
        var payload = new GraphBatchPayload {
            Requests = new List<GraphBatchRequestPayload> {
                new() {
                    Id = request.Id,
                    Method = request.Method.ToString(),
                    Url = request.Url.TrimStart('/'),
                    Headers = request.Headers,
                    Body = request.Body
                }
            }
        };
        return JsonSerializer.SerializeToUtf8Bytes(payload, GraphJsonContext.Default.GraphBatchPayload).Length;
    }

    /// <summary>
    /// Creates a draft message on the server and returns the resulting <see cref="GraphMessage"/>.
    /// </summary>
    /// <returns>The created draft message.</returns>
    public async Task<GraphMessage> CreateDraftMessageAsync(CancellationToken cancellationToken = default) {
        return await CreateDraftMessageAsync(messagePrepared: false, cancellationToken);
    }

    private async Task<GraphMessage> CreateDraftMessageAsync(bool messagePrepared, CancellationToken cancellationToken) {
        if (!messagePrepared) {
            CreateMessage();
        }
        // This entry point always completes through the draft attachment endpoints.
        // Remove any file-backed attachments that happened to fit the simple payload
        // so UploadAttachmentsAsync can add each file exactly once.
        TryRouteConvertedFileAttachmentsThroughUploadSession();

        //var options = new JsonSerializerOptions() {
        //    WriteIndented = true
        //};

        //// Serialize only the GraphMessage to a JSON string, excluding the SaveToSentItems property
        //var messageJson = JsonSerializer.Serialize(MessageContainer.Message, options);

        var messageJson = JsonSerializer.Serialize(MessageContainer.Message, GraphJsonContext.Default.GraphMessage);

        var draftRequestUri = MicrosoftGraphUtils.BuildGraphUri(
            GraphEndpoint.V1,
            MicrosoftGraphUtils.BuildGraphPath(
                "users",
                MessageContainer.Message.From!.Email.Address,
                "mailFolders",
                "drafts",
                "messages"));
        using var draftRequest = new HttpRequestMessage(HttpMethod.Post, draftRequestUri) {
            Content = new StringContent(messageJson, Encoding.UTF8, "application/json")
        };

        // Add the authorization header
        draftRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(TokenType, AccessToken);

        // Send the HTTP request for creating the draft message
        await MicrosoftGraphUtils.ConcurrencySemaphore.WaitAsync(cancellationToken);
        HttpResponseMessage draftResponse;
        try {
            AttachmentDescriptorLifetime.MarkSendAttempted(
                Attachments?.OfType<Mailozaurr.Definitions.AttachmentDescriptor>());
            draftResponse = await _client.SendAsync(draftRequest, cancellationToken);
        } finally {
            MicrosoftGraphUtils.ConcurrencySemaphore.Release();
        }

        using (draftResponse) {
            // Read the response content
            var draftContent = await draftResponse.Content.ReadAsStringAsync();

            if (!draftResponse.IsSuccessStatusCode) {
                var error = JsonSerializer.Deserialize(draftContent, GraphJsonContext.Default.GraphApiError);
                var errorMessage = (error == null || error.Error == null)
                    ? $"Unknown error: {draftContent}"
                    : $"Error code: {error.Error.Code}, message: {error.Error.Message}";
                var retryAfter = ParseRetryAfter(draftResponse);
                throw new GraphApiException(draftResponse.StatusCode, errorMessage, draftContent, retryAfter);
            }

            // Deserialize the draft message
            var draftMessage = JsonSerializer.Deserialize(draftContent, GraphJsonContext.Default.GraphMessage);

            if (draftMessage == null) {
                throw new InvalidOperationException("Failed to create draft message.");
            }

            return draftMessage;
        }
    }

    /// <summary>
    /// Creates a draft message locally and returns its JSON representation.
    /// </summary>
    /// <returns>The JSON payload for the draft message.</returns>
    public string CreateDraftForMg() {
        return CreateDraft();
    }

    /// <summary>
    /// Serializes the current, already prepared Graph message for a draft request.
    /// </summary>
    /// <remarks>
    /// Call <see cref="CreateMessage"/> first. This avoids rebuilding state after
    /// automatic inline-image conversion has rewritten local image references to CIDs.
    /// </remarks>
    /// <returns>The JSON payload for the prepared draft message.</returns>
    public string CreatePreparedDraft() {
        return JsonSerializer.Serialize(MessageContainer.Message, GraphJsonContext.Default.GraphMessage);
    }

    /// <summary>
    /// Serializes the current message to JSON without saving it to the Sent Items folder.
    /// </summary>
    /// <returns>The JSON representation of the message.</returns>
    public string CreateDraft() {
        CreateMessage();
        return CreatePreparedDraft();
    }

    private async Task PostGraphWebhookAsync(GraphSmtpResult result, CancellationToken cancellationToken) {
        try {
            await Helpers.PostWebhookAsync(WebhookUrl, result, GraphJsonContext.Default.GraphSmtpResult, cancellationToken,
                throwOnFailure: true).ConfigureAwait(false);
        } catch (Exception ex) {
            result.PostSendErrors.Add(SuppressSensitiveDiagnostics ? "Webhook notification failed." : $"Webhook notification failed: {ex.Message}");
        }
    }
}
