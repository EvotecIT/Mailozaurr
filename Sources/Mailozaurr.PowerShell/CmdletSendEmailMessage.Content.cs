using Mailozaurr.Definitions;
using MimeKit;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation;

namespace Mailozaurr.PowerShell;

public sealed partial class CmdletSendEmailMessage {
    /// <summary>
    /// <para>Specifies a complete message to send as it is, or content for a new message.</para>
    /// <para>A complete message is an EML, MSG, OFT or TNEF file path, the output of Import-MailFile, an OfficeIMO EmailDocument or composed reply, a MimeKit MimeMessage, or a message read from a mailbox. It goes to its own To, Cc and Bcc recipients with its own From. The From, To, Cc, Bcc, ReplyTo, Subject, Priority, Headers and ListUnsubscribe parameters override it, and -To replaces every recipient of the message. On a signed or encrypted message only the recipients can be overridden.</para>
    /// <para>Content for a new message comes from Mailozaurr or a compatible renderer, with Subject, Html, PlainText, Attachments, InlineResources and Headers properties. Explicit parameters override or extend it. An object with content that can't be mapped is refused.</para>
    /// </summary>
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "DefaultCredentials")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "SecureString")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "oAuth")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "Graph")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "MgGraphRequest")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "Compatibility")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "SendGrid")]
    [Parameter(Mandatory = false, ValueFromPipeline = true, ParameterSetName = "EmailProviders")]
    [Alias("Message", "EmailContent", "RenderResult")]
    public object? Content { get; set; }

    private (string? Subject, string[]? Html, string[]? Text, object[]? Attachment, object[]? InlineAttachment, Hashtable? Headers) _given;

    /// <summary>Keeps what the caller passed. Piped input isn't bound yet.</summary>
    private void SaveGivenContent() => _given = (Subject, HTML, Text, Attachment, InlineAttachment, Headers);

    /// <summary>Starts each message of a pipeline from what the caller passed, without the content of the message before it.</summary>
    private void RestoreGivenContent() => (Subject, HTML, Text, Attachment, InlineAttachment, Headers) = _given;

    private void ApplyContent() {
        if (Content == null) {
            if (IsBound(nameof(Content)) && !new[] { nameof(HTML), nameof(Body), nameof(Text), nameof(Attachment), nameof(InlineAttachment) }.Any(IsBound)) {
                throw new MessageContentException("The content to send is null.");
            }
            return;
        }

        var content = ConvertContent(Content);

        if (!MyInvocation.BoundParameters.ContainsKey(nameof(Subject))) {
            Subject = string.IsNullOrEmpty(content.Subject) ? null : content.Subject;
        }
        if (!IsBodyBound(html: true)) {
            HTML = string.IsNullOrEmpty(content.HtmlBody) ? null : new[] { content.HtmlBody };
        }
        if (!IsBodyBound(html: false)) {
            Text = string.IsNullOrEmpty(content.TextBody) ? null : new[] { content.TextBody };
        }

        Attachment = MergeAttachments(content.Attachments, GetExplicitAttachments(nameof(Attachment)));
        InlineAttachment = MergeAttachments(content.InlineAttachments, GetExplicitAttachments(nameof(InlineAttachment)));

        Headers = CloneExplicitHeaders();
        if (content.Headers.Count > 0) {
            Headers ??= new Hashtable(StringComparer.OrdinalIgnoreCase);
            foreach (var header in content.Headers) {
                if (!Headers.ContainsKey(header.Key)) {
                    Headers[header.Key] = header.Value;
                }
            }
        }
    }

    private EmailMessageContent ConvertContent(object input) {
        var adapted = PSObject.AsPSObject(input);
        if (adapted.BaseObject is EmailMessageContent existing) {
            return existing;
        }

        var content = RenderedContentReader.Read(adapted, ReadContentProperty, replacesBody: IsBodyBound(html: true) || IsBodyBound(html: false),
            addsAttachments: IsBound(nameof(Attachment)) || IsBound(nameof(InlineAttachment)), adapted.BaseObject.GetType().FullName);
        foreach (string name in new[] { "To", "Cc", "Bcc" }) {
            if (ReadContentProperty(adapted, name, out var recipients) && !IsBound(name) &&
                recipients is not null and not string { Length: 0 } and not ICollection { Count: 0 }) {
                WriteWarning($"Send-EmailMessage - The content has '{name}' recipients, which are not used. Specify -{name}.");
            }
        }
        return content;
    }

    private bool IsBound(string parameterName) => MyInvocation.BoundParameters.ContainsKey(parameterName);

    private static bool ReadContentProperty(object source, string name, out object? value) {
        if (source is IDictionary dictionary) {
            value = dictionary.Contains(name) ? UnwrapValue(dictionary[name]) : null;
            return dictionary.Contains(name);
        }

        var property = PSObject.AsPSObject(source).Properties[name];
        value = UnwrapValue(property?.Value);
        if (name == "Headers" && value is PSObject custom && custom.Properties["Value"] == null) {
            // An object with one property for each header.
            var headers = new Hashtable(StringComparer.OrdinalIgnoreCase);
            foreach (var header in custom.Properties) headers[header.Name] = header.Value;
            value = headers;
        }
        return property != null;
    }

    private static object? UnwrapValue(object? value) {
        if (value is PSObject { BaseObject: not PSCustomObject } wrapped) value = wrapped.BaseObject;
        return value is object[] or ArrayList ? ((IEnumerable)value).Cast<object?>().Select(UnwrapValue).ToArray() : value;
    }

    private static object[]? MergeAttachments(IEnumerable<AttachmentDescriptor> contentAttachments, object[]? explicitAttachments) {
        var merged = contentAttachments.Cast<object>().ToList();
        if (explicitAttachments != null) {
            merged.AddRange(explicitAttachments.Where(item => item != null));
        }
        return merged.Count == 0 ? null : merged.ToArray();
    }

    private object[]? GetExplicitAttachments(string parameterName) =>
        MyInvocation.BoundParameters.TryGetValue(parameterName, out var value) ? value as object[] : null;

    private Hashtable? CloneExplicitHeaders() {
        if (!MyInvocation.BoundParameters.TryGetValue(nameof(Headers), out var value) || value is not IDictionary source) {
            return null;
        }

        var clone = new Hashtable(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in source) {
            clone[entry.Key] = entry.Value;
        }
        return clone;
    }
}
