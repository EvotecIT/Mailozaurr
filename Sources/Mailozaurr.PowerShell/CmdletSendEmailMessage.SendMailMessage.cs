using System.Management.Automation;
using System.Text.RegularExpressions;

namespace Mailozaurr.PowerShell;

/// <summary>What Send-MailMessage scripts rely on: -Body, $PSEmailServer, several reply addresses and piped attachments.</summary>
public sealed partial class CmdletSendEmailMessage {
    private static readonly Regex HtmlMarkup = new("<[a-zA-Z!/][^>]*>", RegexOptions.CultureInvariant);
    private static readonly Regex SeparateLines = new(@"\S[^\S\r\n]*\r?\n\s*\S", RegexOptions.CultureInvariant);

    private readonly List<object> _pipedAttachments = new();
    private bool _contentIsArgument;
    private bool _pipedAttachmentFailed;

    private bool IsBodyPlainText => IsBound(nameof(BodyAsHtml)) && !BodyAsHtml.IsPresent;

    private bool IsBodyBound(bool html) => IsBound(html ? nameof(HTML) : nameof(Text)) || IsBound(nameof(Body)) && IsBodyPlainText != html;

    private string[]? ReplyToAddresses => ReplyTo?.Where(address => !string.IsNullOrWhiteSpace(address)).ToArray() is { Length: > 0 } addresses ? addresses : null;

    private string? SingleReplyTo => ReplyToAddresses is { Length: > 1 }
        ? throw new PSArgumentException("Several -ReplyTo addresses work with SMTP and Gmail only. Give one address.")
        : ReplyToAddresses?[0];

    private void ApplyBody() {
        if (!IsBound(nameof(Body))) return;
        bool plainText = IsBodyPlainText;
        string other = plainText ? nameof(Text) : nameof(HTML);
        if (IsBound(other)) throw new PSArgumentException($"-Body and -{other} set the same part of the message. Use one of them.");
        if (plainText) {
            Text = Body;
            return;
        }
        HTML = Body;
        string body = string.Join("", Body ?? Array.Empty<string>());
        if (!IsBound(nameof(BodyAsHtml)) && SeparateLines.IsMatch(body) && !HtmlMarkup.IsMatch(body)) {
            WriteWarning("Send-EmailMessage - -Body is sent as HTML, which shows these lines as one. Use -Text, or add -BodyAsHtml:$false, to send plain text as Send-MailMessage does.");
        }
    }

    private void ApplyDefaultServer() {
        if (IsBound(nameof(Server))) return;
        string? server = LanguagePrimitives.ConvertTo<string>(SessionState.PSVariable.GetValue("PSEmailServer"));
        if (string.IsNullOrWhiteSpace(server)) {
            throw new PSArgumentException("No SMTP server was given. Use -Server or set the $PSEmailServer variable. For another provider, add its parameter, such as -Graph.");
        }
        Server = new[] { server!.Trim() };
        // This variable belongs to Send-MailMessage, which connects to port 25.
        if (!IsBound(nameof(Port))) Port = 25;
    }

    /// <summary>Keeps a piped file for the one message sent at the end, when the command has a body for that message.</summary>
    private bool CollectPipedAttachment() {
        if (_contentIsArgument || Content == null || !IsBodyBound(html: true) && !IsBodyBound(html: false)) return false;
        object input = AttachmentInputConverter.UnwrapPowerShellObject(Content);
        string? path = input is DirectoryInfo folder ? folder.FullName : AttachmentInputConverter.GetPath(input);
        if (path == null) return false;

        string resolved = ResolveAttachmentPath(path);
        if (File.Exists(resolved)) {
            _pipedAttachments.Add(new FileInfo(resolved));
        } else {
            _pipedAttachmentFailed = true;
            WriteError(new ErrorRecord(new FileNotFoundException($"'{path}' is not a file that can be attached. The message is not sent."),
                "AttachmentNotFound", ErrorCategory.ObjectNotFound, path));
        }
        return true;
    }

    private void SendPipedAttachments() {
        if (_pipedAttachments.Count == 0 || _pipedAttachmentFailed) return;
        Content = null;
        Attachment = (GetExplicitAttachments(nameof(Attachment)) ?? Array.Empty<object>()).Concat(_pipedAttachments).ToArray();
        SendRecord();
    }
}
