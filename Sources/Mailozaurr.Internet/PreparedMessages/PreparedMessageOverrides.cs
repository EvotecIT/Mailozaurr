using System.Text.RegularExpressions;

namespace Mailozaurr;

/// <summary>Header values that replace those of a <see cref="PreparedMessage"/>. Values left null keep the message's own.</summary>
public sealed class PreparedMessageOverrides {
    private static readonly Regex ManagedHeader = new(
        @"\A(?:From|Sender|To|Cc|Bcc|Reply-To|Subject|MIME-Version|Return-Path|Content-.+|Resent-.+)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Sender. The message's Sender header is removed with the old From address.</summary>
    public MailboxAddress? From { get; set; }

    /// <summary>Primary recipients. They replace every recipient of the message, so its own Cc and Bcc apply only when repeated here.</summary>
    public IReadOnlyList<MailboxAddress>? To { get; set; }

    /// <summary>Carbon-copy recipients.</summary>
    public IReadOnlyList<MailboxAddress>? Cc { get; set; }

    /// <summary>Blind-copy recipients.</summary>
    public IReadOnlyList<MailboxAddress>? Bcc { get; set; }

    /// <summary>Reply addresses.</summary>
    public IReadOnlyList<MailboxAddress>? ReplyTo { get; set; }

    /// <summary>Subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Priority.</summary>
    public MessagePriority? Priority { get; set; }

    /// <summary>Other headers. Each one replaces all headers with the same name.</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; set; }

    /// <summary>Unsubscribe headers.</summary>
    public ListUnsubscribeOptions? ListUnsubscribe { get; set; }

    internal bool ChangesMoreThanRecipients => From != null || ReplyTo != null || Subject != null || Priority != null ||
        Headers is { Count: > 0 } || ListUnsubscribe != null;

    internal bool IsEmpty => !ChangesMoreThanRecipients && To == null && Cc == null && Bcc == null;

    internal void ApplyTo(MimeMessage message) {
        if (From != null) {
            message.Headers.RemoveAll(HeaderId.Sender);
            Replace(message.From, new[] { From });
        }
        if (To != null) {
            Replace(message.To, To);
            message.Cc.Clear();
            message.Bcc.Clear();
        }
        if (Cc != null) Replace(message.Cc, Cc);
        if (Bcc != null) Replace(message.Bcc, Bcc);
        if (ReplyTo != null) Replace(message.ReplyTo, ReplyTo);
        if (Subject != null) message.Subject = Subject;
        if (Priority is { } priority) ApplyPriority(message, priority);
        foreach (var header in Headers ?? new Dictionary<string, string>()) {
            string name = header.Key.Trim();
            if (ManagedHeader.IsMatch(name)) {
                throw new ArgumentException($"The '{name}' header of a prepared message can't be set as a custom header.");
            }
            message.Headers.RemoveAll(name);
            message.Headers.Add(name, header.Value);
        }
        ListUnsubscribe?.ApplyTo(message);
    }

    private static void ApplyPriority(MimeMessage message, MessagePriority priority) {
        // Readers look at different headers, so none of the old ones may contradict the new value.
        message.Headers.RemoveAll(HeaderId.Importance);
        message.Headers.RemoveAll(HeaderId.XPriority);
        message.Headers.RemoveAll("X-MSMail-Priority");
        message.Headers.RemoveAll(HeaderId.Priority);
        if (priority == MessagePriority.Normal) return;
        message.Priority = priority == MessagePriority.High ? MimeKit.MessagePriority.Urgent : MimeKit.MessagePriority.NonUrgent;
        message.Importance = priority == MessagePriority.High ? MessageImportance.High : MessageImportance.Low;
    }

    private static void Replace(InternetAddressList list, IEnumerable<MailboxAddress> addresses) {
        list.Clear();
        list.AddRange(addresses);
    }
}
