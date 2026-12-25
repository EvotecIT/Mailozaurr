namespace Mailozaurr;

/// <summary>Recognizes S/MIME and PGP/MIME content by its structure.</summary>
internal static class MimeProtection {
    /// <summary>Whether the content or one of its parts is signed or encrypted. Attached messages are not searched.</summary>
    internal static bool IsProtected(MimeEntity? entity) {
        if (entity == null) return false;
        ContentType type = entity.ContentType;
        return type.IsMimeType("multipart", "signed") || type.IsMimeType("multipart", "encrypted") ||
            type.IsMimeType("application", "pkcs7-mime") || type.IsMimeType("application", "x-pkcs7-mime") ||
            entity is Multipart multipart && multipart.Any(IsProtected);
    }
}
