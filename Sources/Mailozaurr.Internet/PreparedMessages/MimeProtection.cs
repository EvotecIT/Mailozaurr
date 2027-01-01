namespace Mailozaurr;

/// <summary>Recognizes S/MIME and PGP/MIME content by its structure.</summary>
internal static class MimeProtection {
    /// <summary>Whether a message body, or a part of its structure, is signed or encrypted.</summary>
    /// <remarks>Attached messages and encrypted files next to the text are ordinary attachments.</remarks>
    internal static bool IsProtected(MimeEntity? body) => body is MimePart part ? IsPkcs7(part) : IsProtectedPart(body);

    private static bool IsProtectedPart(MimeEntity? entity) => entity switch {
        Multipart multipart => multipart.ContentType.IsMimeType("multipart", "signed") ||
            multipart.ContentType.IsMimeType("multipart", "encrypted") || multipart.Any(IsProtectedPart),
        MimePart part => IsPkcs7(part) && !part.IsAttachment && string.IsNullOrEmpty(part.FileName),
        _ => false
    };

    private static bool IsPkcs7(MimePart part) =>
        part.ContentType.IsMimeType("application", "pkcs7-mime") || part.ContentType.IsMimeType("application", "x-pkcs7-mime");
}
