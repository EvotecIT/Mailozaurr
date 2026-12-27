using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Mailozaurr;

/// <summary>A complete message that is sent as it is, over any transport.</summary>
/// <remarks>
/// <para>The body is never changed, so calendar parts, inline images and signed or encrypted content arrive as they were made.
/// Message-ID and Date are kept, and added only when missing.</para>
/// <para>Headers that describe an earlier delivery or a draft are removed: Return-Path, Received, authentication results, ARC,
/// Resent and X-Unsent among them. The message therefore goes to its own To, Cc and Bcc recipients, unless
/// <see cref="WithOverrides"/> names others. Bcc recipients are part of the envelope only and never reach the other recipients.</para>
/// </remarks>
public sealed class PreparedMessage {
    private static readonly Regex DeliveryHeader = new(
        @"\A(?:Return-Path|Received|Received-SPF|Delivered-To|X-Original-To|X-Envelope-To|Envelope-To|Authentication-Results|" +
        @"ARC-.+|Resent-.+|X-MS-Exchange-Organization-.+|X-Unsent|X-Mozilla-(?:Status2?|Keys|Draft-Info))\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // One message can be queued for several recipients in turn, so its Message-ID does not identify a submission.
    private static readonly ConditionalWeakTable<MimeMessage, string> QueueIds = new();

    private readonly MimeMessage _message;

    private PreparedMessage(MimeMessage message, bool signaturesRemoved) {
        _message = message;
        Warnings = signaturesRemoved
            ? new[] { "The DKIM, DomainKeys or ARC signatures of the original delivery were removed. The message is sent without them." }
            : Array.Empty<string>();
        IsProtected = MimeProtection.IsProtected(message.Body);
    }

    /// <summary>Whether the message contains S/MIME or PGP protected content. Only its recipients can be overridden.</summary>
    public bool IsProtected { get; }

    /// <summary>What is sent differently from the original, such as a removed DKIM, DomainKeys or ARC signature.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Address the message is sent from: Sender when present, otherwise the first From address.</summary>
    public MailboxAddress? Sender => _message.Sender ?? _message.From.Mailboxes.FirstOrDefault();

    /// <summary>Envelope recipients from To, Cc and Bcc, without duplicates.</summary>
    public IReadOnlyList<MailboxAddress> Recipients => _message.GetRecipients(onlyUnique: true).ToArray();

    /// <summary>Decoded subject.</summary>
    public string? Subject => _message.Subject;

    /// <summary>Uses a copy of a MIME message.</summary>
    /// <param name="message">Message to send. It is not modified.</param>
    /// <exception cref="MessageContentException">The message has headers only, or its content can't be read.</exception>
    public static PreparedMessage FromMimeMessage(MimeMessage message) => FromMimeMessage(message, signaturesRemoved: false);

    internal static PreparedMessage FromMimeMessage(MimeMessage message, bool signaturesRemoved) {
        if (message == null) throw new ArgumentNullException(nameof(message));
        // A mailbox search can return messages with headers only. A loaded message always has a body, even an empty one.
        if (message.Body == null) throw new MessageContentException("Only the headers of the message are loaded, so its content would be lost. Load the complete message.");
        MimeMessage copy;
        try {
            copy = MimeTransport.Copy(message);
        } catch (Exception exception) when (exception is IOException or ObjectDisposedException or NotSupportedException) {
            throw new MessageContentException($"The content of the message can't be read: {exception.Message}", exception);
        }
        return Prepare(copy, signaturesRemoved);
    }

    /// <summary>Returns a copy with some headers replaced. The body stays the same.</summary>
    /// <param name="overrides">Values to replace.</param>
    /// <exception cref="MessageContentException">The message is signed or encrypted and more than its recipients would change.</exception>
    public PreparedMessage WithOverrides(PreparedMessageOverrides overrides) {
        if (overrides == null) throw new ArgumentNullException(nameof(overrides));
        if (overrides.IsEmpty) return this;
        if (IsProtected && overrides.ChangesMoreThanRecipients) {
            throw new MessageContentException(
                "The message is signed or encrypted, so only its To, Cc and Bcc recipients can be overridden. " +
                "Make the other changes before it is signed.");
        }
        MimeMessage copy = MimeTransport.Copy(_message);
        overrides.ApplyTo(copy);
        // The signature of the original transport covers headers that just changed.
        bool removed = RemoveHeaders(copy, header => header.Id is HeaderId.DkimSignature or HeaderId.DomainKeySignature);
        return new PreparedMessage(copy, removed || Warnings.Count > 0);
    }

    /// <summary>Creates an independent message for a transport, including its Bcc header.</summary>
    /// <exception cref="MessageContentException">The message has no sender or no recipients.</exception>
    public MimeMessage CreateMessage() {
        if (Sender == null) throw new MessageContentException("The message has no From address. Specify the sender.");
        if (Recipients.Count == 0) throw new MessageContentException("The message has no To, Cc or Bcc recipients. Specify at least one.");
        MimeMessage message = MimeTransport.Copy(_message);
        QueueIds.Add(message, $"{message.MessageId}#{Guid.NewGuid():N}");
        return message;
    }

    /// <summary>Identifies a queued message: its Message-ID, or an own value for each submission of a prepared message.</summary>
    internal static string? GetQueueId(MimeMessage message) => QueueIds.TryGetValue(message, out string? id) ? id : message.MessageId;

    private static PreparedMessage Prepare(MimeMessage message, bool signaturesRemoved) {
        signaturesRemoved |= RemoveHeaders(message, header => DeliveryHeader.IsMatch(header.Field));
        if (string.IsNullOrEmpty(message.MessageId)) message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId();
        if (!message.Headers.Contains(HeaderId.Date)) message.Date = DateTimeOffset.Now;
        return new PreparedMessage(message, signaturesRemoved);
    }

    /// <summary>Returns whether one of the removed headers was a transport signature.</summary>
    private static bool RemoveHeaders(MimeMessage message, Func<Header, bool> matches) {
        bool signature = false;
        for (int index = message.Headers.Count - 1; index >= 0; index--) {
            if (!matches(message.Headers[index])) continue;
            signature |= message.Headers[index].Id is HeaderId.DkimSignature or HeaderId.DomainKeySignature or HeaderId.ArcSeal or HeaderId.ArcMessageSignature;
            message.Headers.RemoveAt(index);
        }
        return signature;
    }
}
