namespace Mailozaurr;

/// <summary>Signals that Graph may have accepted a message whose submission lost confirmation.</summary>
public sealed class GraphDeliveryUnknownException : MailDeliveryUnknownException {
    internal const string Guidance = "Microsoft Graph delivery is unknown. Check message trace before resubmitting.";

    internal GraphDeliveryUnknownException(Exception? innerException = null)
        : base(Guidance, innerException) { }
}
