using Mailozaurr;
using Mailozaurr.Definitions;
using System;
using System.IO;
using System.Management.Automation;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace Mailozaurr.PowerShell;

public sealed partial class CmdletSendEmailMessage : PSCmdlet {
    private ActionPreference errorAction;
    private InternalLogger? _logger;
    private InternalLogger? _previousLogger;
    private LogCollector? _logCollector;
    private EventHandler<LogEventArgs>? _onVerbose;
    private EventHandler<LogEventArgs>? _onWarning;
    private EventHandler<LogEventArgs>? _onError;
    private EventHandler<LogEventArgs>? _onInformation;

    /// <summary>
    /// Begin block
    /// </summary>
    protected override void BeginProcessing() {
        // Initialize the logger to be able to see verbose, warning, debug, error, progress, and information messages.
        _logger = new InternalLogger();
        _logCollector = new LogCollector();

        _onVerbose = (_, e) => _logCollector!.LogVerbose(e.FullMessage);
        _onWarning = (_, e) => _logCollector!.LogWarning(e.FullMessage);
        _onError = (_, e) => _logCollector!.LogError(e.FullMessage);
        _onInformation = (_, e) => _logCollector!.LogInformation(e.FullMessage);

        _logger.OnVerboseMessage += _onVerbose;
        _logger.OnWarningMessage += _onWarning;
        _logger.OnErrorMessage += _onError;
        _logger.OnInformationMessage += _onInformation;

        _previousLogger = LoggingMessages.Logger;
        LoggingMessages.Logger = _logger;

        // Get the error action preference as user requested
        // It first sets the error action to the default error action preference
        // If the user has specified the error action, it will set the error action to the user specified error action
        object? preferenceValue = this.SessionState.PSVariable.GetValue("ErrorActionPreference");
        if (!Enum.TryParse(preferenceValue?.ToString(), ignoreCase: true, out errorAction)) {
            errorAction = ActionPreference.Continue;
        }
        if (this.MyInvocation.BoundParameters.ContainsKey("ErrorAction")) {
            string? errorActionString = this.MyInvocation.BoundParameters["ErrorAction"]?.ToString();
            if (errorActionString != null && Enum.TryParse(errorActionString, true, out ActionPreference actionPreference)) {
                errorAction = actionPreference;
            }
        }

        _contentIsArgument = IsBound(nameof(Content));
        SaveGivenContent();
        if (UseConnectionPool.IsPresent) {
            SmtpConnectionPool.SetMaxPoolSize(ConnectionPoolSize);
        }
    }
    /// <summary>
    /// Process the record.
    /// </summary>
    protected override void ProcessRecord() {
        if (CollectPipedAttachment()) return;
        RestoreGivenContent();
        SendRecord();
    }

    private void SendRecord() {
        try {
            ProcessMessage();
        } catch (MessageContentException exception) {
            // One message of several in the pipeline. Nothing was sent for it.
            WriteError(new ErrorRecord(exception, "MessageNotSent", ErrorCategory.InvalidData, Content));
        }
    }

    private void ProcessMessage() {
        _prepared = ResolvePreparedMessage();
        if (_prepared == null) {
            if (From == null) throw new PSArgumentException("-From is required, unless -Content is a complete message with a From address.");
            ApplyBody();
            ApplyContent();
        }
        ResolveFilePaths();
        Attachment = FilterExistingPaths(Attachment, nameof(Attachment));
        InlineAttachment = FilterExistingPaths(InlineAttachment, nameof(InlineAttachment));
        var (fromEmailRaw, fromNameRaw) = Helpers.GetEmailAndName(_prepared == null ? From : null);
        string fromEmail = fromEmailRaw ?? string.Empty;
        string fromName = fromNameRaw ?? string.Empty;

        try {
            ResolveDeliveryOptions();
            if (_prepared != null) _prepared = _prepared.WithOverrides(CreateOverrides());
            if (SendGrid || EmailProvider == EmailProvider.SendGrid) {
                ProcessSendGrid(fromEmail, fromName);
            } else if (EmailProvider == EmailProvider.Mailgun) {
                ProcessMailgun(fromEmail, fromName);
            } else if (EmailProvider == EmailProvider.SES) {
                ProcessSes(fromEmail, fromName);
            } else if (EmailProvider == EmailProvider.Gmail) {
                ProcessGmail(fromEmail, fromName);
            } else if (Graph) {
                ProcessGraph(fromEmail, fromName);
            } else if (MgGraphRequest) {
                ProcessMgGraphRequest(fromEmail, fromName).GetAwaiter().GetResult();
            } else {
                ProcessSmtp(fromEmail, fromName);
            }
        } finally {
            AttachmentInputConverter.ReleaseStaging(Attachment);
            AttachmentInputConverter.ReleaseStaging(InlineAttachment);
            if (_logCollector != null) {
                LogEmitter.EmitLogs(_logCollector, this);
            }
        }
    }

    private void ProcessSendGrid(string fromEmail, string fromName) {
        if (Credential == null) {
            throw new InvalidOperationException("Credential is required for SendGrid processing.");
        }
        var logCollector = new LogCollector();
        using SendGridClient sendGrid = new SendGridClient();
        sendGrid.LogCollector = logCollector;
        sendGrid.From = Helpers.GetFromObject(fromEmail, fromName);
        if (Bcc != null) sendGrid.Bcc = Bcc.ToList();
        if (Cc != null) sendGrid.Cc = Cc.ToList();
        if (To != null) sendGrid.To = To.ToList();
        sendGrid.ReplyTo = SingleReplyTo;
        sendGrid.Subject = Subject ?? string.Empty;
        if (Text != null) sendGrid.Text = string.Join("", Text);
        if (HTML != null) sendGrid.Html = string.Join("", HTML);
        sendGrid.Priority = Priority;
        sendGrid.Attachments = AttachmentInputConverter.Convert(Attachment);
        sendGrid.InlineAttachments = AttachmentInputConverter.Convert(InlineAttachment);
        if (CreateProviderHeaders() is { } headers) sendGrid.Headers = headers;
        sendGrid.SeparateTo = SeparateTo;
        sendGrid.ErrorAction = errorAction;
        sendGrid.RetryCount = RetryCount;
        sendGrid.RetryDelayMilliseconds = RetryDelayMilliseconds;
        sendGrid.RetryDelayBackoff = RetryDelayBackoff;
        sendGrid.RetryAlways = RetryAlways.IsPresent;
        sendGrid.MaxDelayMilliseconds = MaxDelayMilliseconds;
        sendGrid.JitterMilliseconds = JitterMilliseconds;
        NetworkCredential networkCredential = new NetworkCredential(Credential.UserName, Credential.Password);
        sendGrid.Credentials = networkCredential;
        if (_prepared != null) sendGrid.UseMessage(_prepared);
        else sendGrid.CreateMessage();
        sendGrid.DryRun = !ShouldProcess(sendGrid.SentTo, "Sending email message via SendGrid");
        var result = sendGrid.SendEmailAsync().GetAwaiter().GetResult();
        LogEmitter.EmitLogs(logCollector, this);
        if (!Suppress) {
            WriteObject(result);
        }
    }

    private void ProcessMailgun(string fromEmail, string fromName) {
        if (Credential == null) {
            throw new InvalidOperationException("Credential is required for Mailgun processing.");
        }
        var logCollector = new LogCollector();
        using MailgunClient mailgun = new MailgunClient();
        mailgun.LogCollector = logCollector;
        mailgun.From = Helpers.GetFromObject(fromEmail, fromName);
        if (Bcc != null) mailgun.Bcc = Bcc.ToList();
        if (Cc != null) mailgun.Cc = Cc.ToList();
        if (To != null) mailgun.To = To.ToList();
        mailgun.ReplyTo = SingleReplyTo;
        mailgun.Subject = Subject ?? string.Empty;
        if (Text != null) mailgun.Text = string.Join("", Text);
        if (HTML != null) mailgun.Html = string.Join("", HTML);
        mailgun.Attachments = AttachmentInputConverter.Convert(Attachment);
        mailgun.InlineAttachments = AttachmentInputConverter.Convert(InlineAttachment);
        if (CreateProviderHeaders() is { } headers) mailgun.Headers = headers;
        mailgun.ErrorAction = errorAction;
        mailgun.RetryCount = RetryCount;
        mailgun.RetryDelayMilliseconds = RetryDelayMilliseconds;
        mailgun.RetryDelayBackoff = RetryDelayBackoff;
        mailgun.RetryAlways = RetryAlways.IsPresent;
        mailgun.MaxDelayMilliseconds = MaxDelayMilliseconds;
        mailgun.JitterMilliseconds = JitterMilliseconds;
        NetworkCredential networkCredential = new NetworkCredential(Credential.UserName, Credential.Password);
        mailgun.Credentials = networkCredential;
        if (_prepared != null) mailgun.UseMessage(_prepared);
        mailgun.DryRun = !ShouldProcess(mailgun.SentTo, "Sending email message via Mailgun");
        var result = mailgun.SendEmailAsync().GetAwaiter().GetResult();
        LogEmitter.EmitLogs(logCollector, this);
        if (!Suppress) {
            WriteObject(result);
        }
    }

    private void ProcessSes(string fromEmail, string fromName) {
        if (Credential == null) {
            throw new InvalidOperationException("Credential is required for SES processing.");
        }
        var logCollector = new LogCollector();
        using SesClient ses = new SesClient();
        ses.LogCollector = logCollector;
        ses.From = Helpers.GetFromObject(fromEmail, fromName);
        if (Bcc != null) ses.Bcc = Bcc.ToList();
        if (Cc != null) ses.Cc = Cc.ToList();
        if (To != null) ses.To = To.ToList();
        ses.ReplyTo = SingleReplyTo;
        ses.Subject = Subject ?? string.Empty;
        if (Text != null) ses.Text = string.Join("", Text);
        if (HTML != null) ses.Html = string.Join("", HTML);
        ses.Attachments = AttachmentInputConverter.Convert(Attachment);
        ses.InlineAttachments = AttachmentInputConverter.Convert(InlineAttachment);
        if (CreateProviderHeaders() is { } headers) ses.Headers = headers;
        ses.ErrorAction = errorAction;
        ses.RetryCount = RetryCount;
        ses.RetryDelayMilliseconds = RetryDelayMilliseconds;
        ses.RetryDelayBackoff = RetryDelayBackoff;
        ses.RetryAlways = RetryAlways.IsPresent;
        ses.MaxDelayMilliseconds = MaxDelayMilliseconds;
        ses.JitterMilliseconds = JitterMilliseconds;
        var region = Region;
        if (region != null && region.Length > 0) {
            ses.Region = region;
        }
        NetworkCredential networkCredential = new NetworkCredential(Credential.UserName, Credential.Password);
        ses.Credentials = networkCredential;
        if (_prepared != null) ses.UseMessage(_prepared);
        ses.DryRun = !ShouldProcess(ses.SentTo, "Sending email message via SES");
        var result = ses.SendEmailAsync().GetAwaiter().GetResult();
        LogEmitter.EmitLogs(logCollector, this);
        if (!Suppress) {
            WriteObject(result);
        }
    }

    private void ProcessGmail(string fromEmail, string fromName) {
        var smtp = new Smtp();
        smtp.From = Helpers.GetFromObject(fromEmail, fromName);
        if (Bcc != null) smtp.Bcc = Bcc.ToList();
        if (Cc != null) smtp.Cc = Cc.ToList();
        if (To != null) smtp.To = To.ToList();
        smtp.ReplyTo = ReplyToAddresses;
        smtp.Subject = Subject ?? string.Empty;
        if (Text != null) smtp.TextBody = string.Join("", Text);
        if (HTML != null) smtp.HtmlBody = string.Join("", HTML);
        smtp.Attachments = AttachmentInputConverter.Convert(Attachment);
        smtp.InlineAttachments = AttachmentInputConverter.Convert(InlineAttachment);
        smtp.Priority = Priority;
        if (CreateProviderHeaders() is { } headers) smtp.Headers = headers;
        ComposeMessage(smtp);

        if (Credential == null) {
            throw new InvalidOperationException("Credential is required for Gmail processing.");
        }

        var net = Credential.GetNetworkCredential();
        var oauth = new OAuthCredential {
            UserName = net.UserName,
            AccessToken = net.Password,
            ExpiresOn = System.DateTimeOffset.MaxValue
        };

        using var client = new GmailApiClient(oauth);
        try {
            if (ShouldProcess(smtp.SentTo, "Sending email message via Gmail API")) {
                var account = GmailAccount;
                if (account == null || account.Length == 0) {
                    throw new ArgumentException("GmailAccount is required when using Gmail API.", nameof(GmailAccount));
                }
                var msg = client.SendAsync(account, smtp.Message, smtp.MarkTransportAttempted).GetAwaiter().GetResult();
                if (!Suppress) {
                    WriteObject(new SmtpResult(true, EmailAction.Send, smtp.SentTo, smtp.SentFrom, "GmailApi", 0, smtp.Stopwatch.Elapsed, msg.Id));
                }
            } else if (!Suppress) {
                WriteObject(new SmtpResult(false, EmailAction.Send, smtp.SentTo, smtp.SentFrom, "GmailApi", 0, smtp.Stopwatch.Elapsed, "", "Email not sent (WhatIf)"));
            }
        } finally {
            smtp.Dispose();
        }
    }

    private void ApplyGraphBody(Graph graph) {
        if (HTML != null) {
            graph.HTML = string.Join("", HTML);
            graph.ContentType = "HTML";
            return;
        }

        graph.HTML = string.Join("", Text ?? Array.Empty<string>());
        graph.ContentType = "Text";
    }

    private void ProcessGraph(string fromEmail, string fromName) {
        if (Credential == null) {
            throw new InvalidOperationException("Credential is required for Graph processing.");
        }
        using Graph graph = new Graph();
        graph.ChunkSize = ChunkSize;
        graph.From = Helpers.GetFromObject(fromEmail, fromName);
        graph.To = To;
        graph.Cc = Cc;
        graph.Bcc = Bcc;
        graph.ReplyTo = SingleReplyTo;
        graph.Subject = Subject ?? string.Empty;
        graph.Priority = Priority;
        graph.DoNotSaveToSentItems = DoNotSaveToSentItems;
        graph.ErrorAction = errorAction;
        graph.RetryCount = RetryCount;
        graph.RetryDelayMilliseconds = RetryDelayMilliseconds;
        graph.RetryDelayBackoff = RetryDelayBackoff;
        graph.RetryAlways = RetryAlways.IsPresent;
        graph.RequestReadReceipt = RequestReadReceipt;
        graph.RequestDeliveryReceipt = RequestDeliveryReceipt;
        ApplyGraphBody(graph);
        graph.Attachments = MergeGraphAttachments(Attachment, InlineAttachment);
        if (CreateProviderHeaders() is { } headers) graph.Headers = headers;
        // Apply optional Graph policy without introducing new cmdlets
        var defaultPolicy = MailozaurrOptions.DefaultGraphPolicy;
        var retryCountBound = MyInvocation.BoundParameters.ContainsKey(nameof(RetryCount));
        var applyPolicy = defaultPolicy != null
            || GraphMaxConcurrency > 0
            || MaxDelayMilliseconds > 0
            || JitterMilliseconds > 0
            || EnableSmtpFallback.IsPresent
            || retryCountBound
            || (RetryDelayMilliseconds > 0 && this.MyInvocation.BoundParameters.ContainsKey(nameof(RetryDelayMilliseconds)));

        if (applyPolicy) {
            var p = defaultPolicy != null
                ? new GraphSendPolicy {
                    MaxConcurrency = defaultPolicy.MaxConcurrency,
                    MaxRetries = defaultPolicy.MaxRetries,
                    BaseDelayMs = defaultPolicy.BaseDelayMs,
                    MaxDelayMs = defaultPolicy.MaxDelayMs,
                    JitterMs = defaultPolicy.JitterMs,
                    RetryOnTransient = defaultPolicy.RetryOnTransient,
                    EnableSmtpFallback = defaultPolicy.EnableSmtpFallback
                }
                : new GraphSendPolicy { MaxRetries = RetryCount };
            if (retryCountBound) p.MaxRetries = RetryCount;
            if (RetryDelayMilliseconds > 0 && this.MyInvocation.BoundParameters.ContainsKey(nameof(RetryDelayMilliseconds))) p.BaseDelayMs = RetryDelayMilliseconds;
            if (MaxDelayMilliseconds > 0) p.MaxDelayMs = MaxDelayMilliseconds;
            if (JitterMilliseconds > 0) p.JitterMs = JitterMilliseconds;
            if (GraphMaxConcurrency > 0) p.MaxConcurrency = GraphMaxConcurrency;
            if (EnableSmtpFallback.IsPresent) p.EnableSmtpFallback = true;

            graph.WithSendPolicy(p);
        }
        if (_prepared != null) graph.UseMessage(_prepared);
        else graph.CreateAttachments();
        long graphSize = graph.RawAttachmentSizeBytes;
        if (graphSize > GraphAttachmentLimitBytes) {
            WriteError(new ErrorRecord(
                new ArgumentException("Attachments exceed Graph limit of 150MB."),
                "GraphAttachmentLimitExceeded",
                ErrorCategory.InvalidData,
                null));
            LogEmitter.EmitLogs(graph.LogCollector, this);
            return;
        }

        graph.DryRun = !ShouldProcess(graph.SentTo, "Sending email message via Graph");
        if (graph.DryRun) {
            LoggingMessages.Logger.WriteVerbose("Send-EmailMessage - Skipping authentication");
            var status = graph.SendMessageOnCallingThread();
            if (!Suppress) {
                WriteObject(status);
            }
            LogEmitter.EmitLogs(graph.LogCollector, this);
            return;
        }

        NetworkCredential networkCredential = new NetworkCredential(Credential.UserName, Credential.Password);
        try {
            string userName = networkCredential.UserName;
            MicrosoftCloud? cloud = GraphCredential.TakeCloud(ref userName);
            if (string.Equals(userName, CmdletConvertToGraphCertificateCredential.AccessTokenCredentialUserName, StringComparison.Ordinal)) {
                graph.Cloud = cloud ?? MicrosoftCloud.Global;
                graph.AccessToken = networkCredential.Password;
                graph.TokenType = "Bearer";
            } else {
                graph.Authenticate(networkCredential);
                var connection = graph.ConnectO365GraphAsync().GetAwaiter().GetResult();
                if (!connection.Status) {
                    WriteGraphFailure(connection);
                    LogEmitter.EmitLogs(graph.LogCollector, this);
                    return;
                }
            }
            // PowerShell applies ErrorAction to the final result after any eligible fallback.
            graph.ErrorAction = ActionPreference.Continue;
            var status = graph.SendMessageOnCallingThread();
            if (status.Status) {
                if (!Suppress) WriteObject(status);
            } else {
                WriteGraphFailure(status);
            }
        } catch (GraphApiException ex) {
            WriteError(new ErrorRecord(ex, "GraphApiError", ErrorCategory.InvalidOperation, null));
        }

        LogEmitter.EmitLogs(graph.LogCollector, this);
    }

    private void WriteGraphFailure(SmtpResult result, Exception? exception = null) {
        if (!Suppress) WriteObject(result);

        string message = string.IsNullOrWhiteSpace(result.Error)
            ? $"Graph {result.EmailAction} failed."
            : result.Error!;
        var graphError = (result as GraphSmtpResult)?.GraphError;
        exception ??= result.DeliveryUnknown
            ? new MailDeliveryUnknownException(message)
            : graphError != null && graphError.StatusCode != 0
                ? new GraphApiException(graphError.StatusCode, message, graphError.Raw)
                : new InvalidOperationException(message);
        var record = new ErrorRecord(exception, "GraphSendFailed", ErrorCategory.InvalidOperation, result.SentFrom) {
            ErrorDetails = new ErrorDetails(message)
        };
        WriteError(record);
    }

    private async Task ProcessMgGraphRequest(string fromEmail, string fromName) {
        if (GraphMaxConcurrency > 0) {
            MicrosoftGraphUtils.MaxConcurrentRequests = GraphMaxConcurrency;
        }
        using Graph graph = new Graph();
        graph.ChunkSize = ChunkSize;
        graph.From = Helpers.GetFromObject(fromEmail, fromName);
        graph.To = To;
        graph.Cc = Cc;
        graph.Bcc = Bcc;
        graph.ReplyTo = SingleReplyTo;
        graph.Subject = Subject ?? string.Empty;
        graph.Priority = Priority;
        graph.DoNotSaveToSentItems = DoNotSaveToSentItems;
        graph.ErrorAction = errorAction;
        graph.RetryCount = RetryCount;
        graph.RetryDelayMilliseconds = RetryDelayMilliseconds;
        graph.RetryDelayBackoff = RetryDelayBackoff;
        graph.RequestReadReceipt = RequestReadReceipt;
        graph.RequestDeliveryReceipt = RequestDeliveryReceipt;
        ApplyGraphBody(graph);
        graph.Attachments = MergeGraphAttachments(Attachment, InlineAttachment);
        if (CreateProviderHeaders() is { } headers) graph.Headers = headers;
        if (_prepared != null) graph.UseMessage(_prepared);
        else graph.CreateAttachments();
        long size = graph.RawAttachmentSizeBytes;
        if (size > GraphAttachmentLimitBytes) {
            WriteError(new ErrorRecord(
                new ArgumentException("Attachments exceed Graph limit of 150MB."),
                "GraphAttachmentLimitExceeded",
                ErrorCategory.InvalidData,
                null));
            LogEmitter.EmitLogs(graph.LogCollector, this);
            return;
        }
        // Finalize serialized routing before choosing simple send versus draft.
        // CreateMessage may move file attachments out of an oversized complete request.
        if (_prepared == null) graph.CreateMessage();
        if (!ShouldProcess(graph.SentTo, "Sending email message via Graph (MgGraphRequest)")) {
            LoggingMessages.Logger.WriteVerbose("Send-EmailMessage - Skipping authentication");
            if (!Suppress) {
                WriteObject(new SmtpResult(false, EmailAction.Send, graph.SentTo, graph.SentFrom, "GraphAPI", 0, graph.Stopwatch.Elapsed, "", "Email not sent (WhatIf)"));
            }
            LogEmitter.EmitLogs(graph.LogCollector, this);
            return;
        }
        if (_prepared != null) {
            InvokeMgGraphRequest($"v1.0/users/{graph.SentFrom}/sendMail", EmailAction.Send, graph.PreparedMimeContent!, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed, "text/plain");
            LogEmitter.EmitLogs(graph.LogCollector, this);
            return;
        }
        if (graph.IsLargerAttachment) {
            var json = graph.CreatePreparedDraft();
            MarkMgGraphTransportAttempted();
            var draftMessageId = InvokeMgGraphRequestPOST1($"v1.0/users/{graph.SentFrom}/mailfolders/drafts/messages", EmailAction.SendDraftMessage, json, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed);
            if (draftMessageId == string.Empty) {
                LogEmitter.EmitLogs(graph.LogCollector, this);
                return;
            }
            await graph.PrepareAttachmentsForStreaming();
            foreach (var attachment in graph.AttachmentsPlaceHolders) {
                if (!string.IsNullOrEmpty(attachment.DirectAttachmentJson)) {
                    var attachmentUri = GraphRequestRoute.ForMgGraph(GraphDraftMessageUris.Attachments(graph.SentFrom, draftMessageId));
                    if (!InvokeMgGraphRequestAttachmentPOST(attachmentUri, attachment.DirectAttachmentJson, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed)) {
                        LogEmitter.EmitLogs(graph.LogCollector, this);
                        return;
                    }
                    continue;
                }

                var uploadSessionUri = GraphRequestRoute.ForMgGraph(GraphDraftMessageUris.CreateUploadSession(graph.SentFrom, draftMessageId));
                var uploadUrl = InvokeMgGraphRequestPOST(uploadSessionUri, EmailAction.SendAttachment, attachment.Json, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed);
                if (uploadUrl != string.Empty) {
                    var uploaded = await InvokeMgGraphRequestPUT(graph, uploadUrl, EmailAction.SendAttachment, attachment, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed);
                    if (!uploaded) {
                        LogEmitter.EmitLogs(graph.LogCollector, this);
                        return;
                    }
                } else {
                    graph.LogCollector.LogWarning($"Send-EmailMessage - Unable to create Graph upload session for attachment '{attachment.FileName}'. Draft message was not sent.");
                    LogEmitter.EmitLogs(graph.LogCollector, this);
                    return;
                }
            }
            var sendUri = GraphRequestRoute.ForMgGraph(GraphDraftMessageUris.Send(graph.SentFrom, draftMessageId));
            InvokeMgGraphRequest(sendUri, EmailAction.Send, graph.MessageJson, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed);
            LogEmitter.EmitLogs(graph.LogCollector, this);
        } else {
            MarkMgGraphTransportAttempted();
            InvokeMgGraphRequest($"v1.0/users/{fromEmail}/sendMail", EmailAction.Send, graph.MessageJson, graph.SentFrom, graph.SentTo, graph.Stopwatch.Elapsed);
            LogEmitter.EmitLogs(graph.LogCollector, this);
        }
    }

    /// <summary>
    /// Method to invoke the MgGraphRequest cmdlet
    /// </summary>
    /// <param name="uri"></param>
    /// <param name="action"></param>
    /// <param name="body"></param>
    /// <param name="sentFrom"></param>
    /// <param name="sentTo"></param>
    /// <param name="elapsed"></param>
    /// <param name="contentType"></param>
    private void InvokeMgGraphRequest(string uri, EmailAction action, string body, string sentFrom, string sentTo, TimeSpan elapsed,
        string contentType = "application/json; charset=UTF-8") {
        var parameters = new Hashtable {
            { "Method", "POST" },
            { "Uri", uri },
            { "ContentType", contentType },
            { "Body", body }
        };

        using (var powerShell = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace)) {
            powerShell.AddCommand("Invoke-MgGraphRequest");
            powerShell.AddParameters(parameters);
            powerShell.AddParameter("ErrorAction", ActionPreference.Stop);
            try {
                InvokeMgGraphRequestChecked(powerShell);
                if (!Suppress) {
                    WriteObject(new SmtpResult(true, action, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", "") {
                        DeliveryAccepted = true
                    });
                }
            } catch (RuntimeException ex) {
                var message = $"{GraphDeliveryUnknownException.Guidance} {ex.Message}";
                WriteGraphFailure(new GraphSmtpResult(false, action, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", message) {
                    DeliveryUnknown = true,
                    GraphError = GraphApiErrorParser.Parse(ex.Message)
                });
            }
        }
    }

    private Task<bool> InvokeMgGraphRequestPUT(Graph graph, string uri, EmailAction action, GraphAttachmentPlaceHolder attachment, string sentFrom, string sentTo, TimeSpan elapsed) {
        bool result = graph.ForEachPreparedAttachmentChunk(attachment, (body, contentRange) => {
            var parameters = new Hashtable {
                { "Method", "PUT" },
                { "Uri", uri },
                { "ContentType", "application/json; charset=UTF-8" },
                { "Body", body },
                { "Headers", new Hashtable {
                         { "Content-Range", contentRange },
                        // { "AnchorMailbox", sentFrom }
                    }
                }
            };

            using (var powerShell = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace)) {
                powerShell.AddCommand("Invoke-MgGraphRequest");
                powerShell.AddParameters(parameters);
                powerShell.AddParameter("ErrorAction", ActionPreference.Stop);
                try {
                    InvokeMgGraphRequestChecked(powerShell);
                } catch (RuntimeException ex) {
                    WriteGraphFailure(new GraphSmtpResult(false, action, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", ex.Message) {
                        GraphError = GraphApiErrorParser.Parse(ex.Message)
                    }, ex);
                    return false;
                }
            }
            return true;
        });
        return Task.FromResult(result);
    }

    private void MarkMgGraphTransportAttempted() {
        AttachmentInputConverter.MarkSendAttempted(Attachment);
        AttachmentInputConverter.MarkSendAttempted(InlineAttachment);
    }


    private string InvokeMgGraphRequestPOST(string uri, EmailAction action, string jsonBody, string sentFrom, string sentTo, TimeSpan elapsed) {
        var parameters = new Hashtable {
            { "Method", "POST" },
            { "Uri", uri },
            { "ContentType", "application/json; charset=UTF-8"},
            { "Body", jsonBody }
        };

        using (var powerShell = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace)) {
            powerShell.AddCommand("Invoke-MgGraphRequest");
            powerShell.AddParameters(parameters);
            powerShell.AddParameter("ErrorAction", ActionPreference.Stop);
            try {
                var results = InvokeMgGraphRequestChecked(powerShell);
                if (results.Count > 0) {
                    if (TryGetPowerShellResultValue(results[0], "uploadUrl", out var uploadUrl)) {
                        TryGetPowerShellResultValue(results[0], "@odata.context", out var context);
                        try {
                            // Invoke-MgGraphRequest sends its token along.
                            return MicrosoftCloudEndpoints.RequireUploadFrom(context, uploadUrl);
                        } catch (InvalidOperationException ex) {
                            WriteGraphFailure(new GraphSmtpResult(false, action, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", ex.Message), ex);
                            return "";
                        }
                    }
                    throw new InvalidOperationException("The result does not contain an 'uploadUrl' property.");
                } else {
                    // Handle the case where no results were returned
                    throw new InvalidOperationException("No results were returned from the Invoke-MgGraphRequest command.");
                }
            } catch (RuntimeException ex) {
                WriteGraphFailure(new GraphSmtpResult(false, action, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", ex.Message) {
                    GraphError = GraphApiErrorParser.Parse(ex.Message)
                }, ex);
            }
        }

        return "";
    }

    private string InvokeMgGraphRequestPOST1(string uri, EmailAction action, string jsonBody, string sentFrom, string sentTo, TimeSpan elapsed) {
        var parameters = new Hashtable {
            { "Method", "POST" },
            { "Uri", uri },
            { "ContentType", "application/json; charset=UTF-8"},
            { "Body", jsonBody }
        };
        using (var powerShell = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace)) {
            powerShell.AddCommand("Invoke-MgGraphRequest");
            powerShell.AddParameters(parameters);
            powerShell.AddParameter("ErrorAction", ActionPreference.Stop);
            try {
                var results = InvokeMgGraphRequestChecked(powerShell);
                if (results.Count > 0) {
                    if (TryGetPowerShellResultValue(results[0], "id", out var id)) {
                        return id;
                    }
                    throw new InvalidOperationException("The result does not contain an 'id' property.");
                } else {
                    // Handle the case where no results were returned
                    throw new InvalidOperationException("No results were returned from the Invoke-MgGraphRequest command.");
                }
            } catch (RuntimeException ex) {
                WriteGraphFailure(new GraphSmtpResult(false, action, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", ex.Message) {
                    GraphError = GraphApiErrorParser.Parse(ex.Message)
                }, ex);
            }
        }

        return "";
    }

    private bool InvokeMgGraphRequestAttachmentPOST(string uri, string jsonBody, string sentFrom, string sentTo, TimeSpan elapsed) {
        var parameters = new Hashtable {
            { "Method", "POST" },
            { "Uri", uri },
            { "ContentType", "application/json; charset=UTF-8"},
            { "Body", jsonBody }
        };
        using var powerShell = System.Management.Automation.PowerShell.Create(RunspaceMode.CurrentRunspace);
        powerShell.AddCommand("Invoke-MgGraphRequest");
        powerShell.AddParameters(parameters);
        powerShell.AddParameter("ErrorAction", ActionPreference.Stop);
        try {
            InvokeMgGraphRequestChecked(powerShell);
            return true;
        } catch (RuntimeException ex) {
            WriteGraphFailure(new GraphSmtpResult(false, EmailAction.SendAttachment, sentTo, sentFrom, "GraphAPI", 0, elapsed, "", ex.Message) {
                GraphError = GraphApiErrorParser.Parse(ex.Message)
            }, ex);
            return false;
        }
    }

    private System.Collections.ObjectModel.Collection<PSObject> InvokeMgGraphRequestChecked(System.Management.Automation.PowerShell powerShell) {
        var previousError = GetLatestPowerShellError();
        var results = powerShell.Invoke();
        ThrowIfMgGraphRequestFailed(powerShell, previousError);
        return results;
    }

    private ErrorRecord? GetLatestPowerShellError() {
        var errors = SessionState.PSVariable.GetValue("Error") as System.Collections.IList;
        return errors != null && errors.Count > 0 ? errors[0] as ErrorRecord : null;
    }

    private void ThrowIfMgGraphRequestFailed(System.Management.Automation.PowerShell powerShell, ErrorRecord? previousError) {
        if (!powerShell.HadErrors && powerShell.Streams.Error.Count == 0) return;

        var failure = powerShell.Streams.Error.FirstOrDefault();
        var latestError = GetLatestPowerShellError();
        if (failure == null && !ReferenceEquals(previousError, latestError)) failure = latestError;
        var message = failure?.ErrorDetails?.Message ?? failure?.Exception?.Message
            ?? powerShell.InvocationStateInfo.Reason?.Message
            ?? "Invoke-MgGraphRequest reported an error.";
        throw new RuntimeException(message, failure?.Exception ?? new InvalidOperationException(message));
    }

    private static bool TryGetPowerShellResultValue(PSObject result, string propertyName, out string value) {
        value = string.Empty;
        if (result.BaseObject is IDictionary dictionary) {
            value = dictionary[propertyName]?.ToString() ?? string.Empty;
        } else {
            value = result.Properties[propertyName]?.Value?.ToString() ?? string.Empty;
        }

        return !string.IsNullOrEmpty(value);
    }

    private static object[]? MergeGraphAttachments(object[]? attachments, object[]? inlineAttachments) {
        var merged = attachments?.Where(item => item != null).ToList() ?? new List<object>();
        var inline = AttachmentInputConverter.Convert(inlineAttachments);
        if (inline != null) {
            foreach (var descriptor in inline) {
                merged.Add(GraphAttachment.PrepareInlineDescriptor(descriptor));
            }
        }
        return merged.Count == 0 ? null : merged.ToArray();
    }

    private void ResolveFilePaths() {
        LogPath = ResolveBoundPath(nameof(LogPath));
        SentLogPath = ResolveBoundPath(nameof(SentLogPath));
        MimeMessagePath = ResolveBoundPath(nameof(MimeMessagePath));
        CertificatePath = ResolveBoundPath(nameof(CertificatePath));
        PublicKeyPath = ResolveBoundPath(nameof(PublicKeyPath));
        PrivateKeyPath = ResolveBoundPath(nameof(PrivateKeyPath));
        Attachment = ResolveAttachmentPaths(Attachment);
        InlineAttachment = ResolveAttachmentPaths(InlineAttachment);
    }

    // The location can change between piped messages, so each one starts from the path the caller passed.
    private string? ResolveBoundPath(string parameterName) => PowerShellFileSystemPath.ResolveOptional(SessionState,
        MyInvocation.BoundParameters.TryGetValue(parameterName, out object? path) ? path as string : null);

    private object[]? ResolveAttachmentPaths(object[]? attachments) => attachments?.Select(entry =>
        entry != null && AttachmentInputConverter.UnwrapPowerShellObject(entry) is string path
            ? ResolveAttachmentPath(path)
            : entry!).ToArray();

    // An attachment on an unknown drive is reported as missing, like any other missing file.
    private string ResolveAttachmentPath(string path) {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try {
            return PowerShellFileSystemPath.Resolve(SessionState, path);
        } catch (Exception exception) when (exception is SessionStateException || exception is PSArgumentException) {
            return path;
        }
    }

    private object[]? FilterExistingPaths(object[]? paths, string parameterName) {
        if (paths == null) {
            return null;
        }

        List<object> valid = new();

        foreach (var item in paths) {
            string? path = AttachmentInputConverter.GetPath(item);

            if (path != null) {
                if (path.IndexOfAny(new[] { '*', '?' }) >= 0) {
                    string directory = Path.GetDirectoryName(path) ?? Directory.GetCurrentDirectory();
                    string pattern = Path.GetFileName(path);
                    int startCount = valid.Count;
                    foreach (var file in Directory.GetFiles(directory, pattern)) {
                        if (File.Exists(file)) {
                            valid.Add(new FileInfo(file));
                        }
                    }
                    if (valid.Count == startCount) {
                        WriteWarning($"Send-EmailMessage - No files found for wildcard pattern: {path}. Removing from '{parameterName}'.");
                    }
                    continue;
                }

                if (!File.Exists(path)) {
                    WriteWarning($"Send-EmailMessage - File not found: {path}. Removing from '{parameterName}'.");
                    continue;
                }
            }

            if (item != null) {
                valid.Add(item);
            }
        }

        return valid.Count > 0 ? valid.ToArray() : null;
    }

    /// <summary>
    /// Cleans up logging resources after the cmdlet finishes executing.
    /// </summary>
    protected override void EndProcessing() {
        SendPipedAttachments();
        if (_logger != null) {
            if (_onVerbose != null) _logger.OnVerboseMessage -= _onVerbose;
            if (_onWarning != null) _logger.OnWarningMessage -= _onWarning;
            if (_onError != null) _logger.OnErrorMessage -= _onError;
            if (_onInformation != null) _logger.OnInformationMessage -= _onInformation;
        }
        _onVerbose = null;
        _onWarning = null;
        _onError = null;
        _onInformation = null;
        _logCollector = null;
        if (_previousLogger != null) {
            LoggingMessages.Logger = _previousLogger;
        }
        _previousLogger = null;
        _logger = null;
    }
}
