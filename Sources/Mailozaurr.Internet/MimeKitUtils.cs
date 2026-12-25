using Mailozaurr.NonDeliveryReports;
using MimeKit;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mailozaurr;

/// <summary>
/// Utility methods for working with <see cref="MimeKit"/> objects.
/// </summary>
public static class MimeKitUtils {
    /// <summary>
    /// Saves the provided MIME attachments to the specified directory.
    /// </summary>
    /// <param name="attachments">Collection of MIME entities representing attachments.</param>
    /// <param name="path">Directory path where attachments should be saved.</param>
    public static void SaveAttachments(IEnumerable<MimeEntity> attachments, string path) {
        SaveAttachments(attachments, path, AttachmentFileConflictPolicy.Fail);
    }

    /// <summary>Saves MIME attachments with an explicit atomic conflict policy.</summary>
    public static IReadOnlyList<AttachmentFileSaveResult> SaveAttachments(
        IEnumerable<MimeEntity> attachments,
        string path,
        AttachmentFileConflictPolicy conflictPolicy) {
        if (attachments == null) throw new ArgumentNullException(nameof(attachments));
        var results = new List<AttachmentFileSaveResult>();
        int index = 0;
        foreach (var attachment in attachments) {
            if (attachment is MimePart mp) {
                results.Add(AttachmentFileStore.SaveToDirectory(
                    path,
                    mp.FileName,
                    stream => {
                        if (mp.Content != null) mp.Content.DecodeTo(stream);
                        else mp.WriteTo(stream);
                    },
                    conflictPolicy,
                    index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            } else if (attachment is MessagePart msgPart) {
                string? name = msgPart.ContentDisposition?.FileName ?? msgPart.ContentType.Name;
                results.Add(AttachmentFileStore.SaveToDirectory(
                    path,
                    name,
                    stream => {
                        if (msgPart.Message != null) msgPart.Message.WriteTo(stream);
                        else msgPart.WriteTo(stream);
                    },
                    conflictPolicy,
                    index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            index++;
        }
        return results.AsReadOnly();
    }

    /// <summary>Asynchronously saves MIME attachments with an explicit atomic conflict policy.</summary>
    public static async Task<IReadOnlyList<AttachmentFileSaveResult>> SaveAttachmentsAsync(
        IEnumerable<MimeEntity> attachments,
        string path,
        AttachmentFileConflictPolicy conflictPolicy = AttachmentFileConflictPolicy.Fail,
        CancellationToken cancellationToken = default) {
        if (attachments == null) throw new ArgumentNullException(nameof(attachments));
        var results = new List<AttachmentFileSaveResult>();
        int index = 0;
        foreach (var attachment in attachments) {
            cancellationToken.ThrowIfCancellationRequested();
            if (attachment is MimePart mp) {
                results.Add(await AttachmentFileStore.SaveToDirectoryAsync(
                    path,
                    mp.FileName,
                    async (stream, token) => {
                        if (mp.Content != null) await mp.Content.DecodeToAsync(stream, token).ConfigureAwait(false);
                        else await mp.WriteToAsync(stream, token).ConfigureAwait(false);
                    },
                    conflictPolicy,
                    index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    cancellationToken).ConfigureAwait(false));
            } else if (attachment is MessagePart msgPart) {
                string? name = msgPart.ContentDisposition?.FileName ?? msgPart.ContentType.Name;
                results.Add(await AttachmentFileStore.SaveToDirectoryAsync(
                    path,
                    name,
                    async (stream, token) => {
                        if (msgPart.Message != null) await msgPart.Message.WriteToAsync(stream, token).ConfigureAwait(false);
                        else await msgPart.WriteToAsync(stream, token).ConfigureAwait(false);
                    },
                    conflictPolicy,
                    index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    cancellationToken).ConfigureAwait(false));
            }
            index++;
        }
        return results.AsReadOnly();
    }

    /// <summary>
    /// Attempts to extract all <see cref="NonDeliveryReport"/> instances from a message.
    /// </summary>
    public static IList<NonDeliveryReport> GetNonDeliveryReports(MimeMessage message) {
        var reports = new List<NonDeliveryReport>();
        if (message == null) {
            return reports;
        }

        var status = FindDeliveryStatus(message.Body);
        if (status == null && !SubjectIndicatesNdr(message.Subject)) {
            return reports;
        }

        if (status != null) {
            foreach (var group in status.StatusGroups) {
                var headers = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
                foreach (var header in group) {
                    headers.TryAdd(header.Field, header.Value);
                }

                var report = headers.Count > 0 ? NonDeliveryReport.FromHeaders(headers) : new NonDeliveryReport();
                if (report.Timestamp == System.DateTimeOffset.MinValue) {
                    report.Timestamp = message.Date;
                }
                reports.Add(report);
            }
        } else {
            reports.Add(new NonDeliveryReport { Timestamp = message.Date });
        }

        return reports;
    }

    /// <summary>Attempts to extract the first <see cref="NonDeliveryReport"/> from a message.</summary>
    public static NonDeliveryReport? GetNonDeliveryReport(MimeMessage message) {
        var reports = GetNonDeliveryReports(message);
        return reports.Count > 0 ? reports[0] : null;
    }

    private static MessageDeliveryStatus? FindDeliveryStatus(MimeEntity? entity) {
        if (entity == null) {
            return null;
        }

        if (entity is MessageDeliveryStatus mds) {
            return mds;
        }
        if (entity is Multipart multipart) {
            foreach (var part in multipart) {
                var found = FindDeliveryStatus(part);
                if (found != null) {
                    return found;
                }
            }
        }
        return null;
    }

    private static bool SubjectIndicatesNdr(string? subject) {
        if (string.IsNullOrWhiteSpace(subject)) {
            return false;
        }
        foreach (var p in NonDeliveryReportSubjectPatterns.Values) {
            if (subject!.IndexOf(p, System.StringComparison.OrdinalIgnoreCase) >= 0) {
                return true;
            }
        }
        return false;
    }

    /// <summary>Determines the encryption or signing type of a message.</summary>
    public static EmailEncryption GetEncryption(MimeMessage message) {
        if (message.Body is MultipartEncrypted encrypted) {
            var protocol = encrypted.ContentType.Parameters["protocol"];
            if (!string.IsNullOrEmpty(protocol) && protocol!.Equals("application/pgp-encrypted", System.StringComparison.OrdinalIgnoreCase)) {
                return EmailEncryption.PgpEncrypted;
            }
        }

        if (message.Body is ApplicationPkcs7Mime pkcs7 && pkcs7.SecureMimeType == SecureMimeType.EnvelopedData) {
            return EmailEncryption.SmimeEncrypted;
        }

        if (message.Body is MultipartSigned signed) {
            var mimeType = signed.Count > 1 ? signed[1].ContentType?.MimeType : null;
            if (string.Equals(mimeType, "application/pgp-signature", System.StringComparison.OrdinalIgnoreCase)) {
                return EmailEncryption.PgpSigned;
            }
            if (string.Equals(mimeType, "application/pkcs7-signature", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mimeType, "application/x-pkcs7-signature", System.StringComparison.OrdinalIgnoreCase)) {
                return EmailEncryption.SmimeSigned;
            }
        }

        return EmailEncryption.None;
    }

    /// <summary>Decrypts a PGP encrypted message using the specified private key.</summary>
    public static MimeMessage DecryptPgp(MimeMessage message, string privateKeyPath, string password) {
        if (GetEncryption(message) != EmailEncryption.PgpEncrypted) return message;
        using var ctx = new EphemeralOpenPgpContext(password);
        using (var sec = File.OpenRead(privateKeyPath))
            ctx.Import(new Org.BouncyCastle.Bcpg.OpenPgp.PgpSecretKeyRingBundle(new Org.BouncyCastle.Bcpg.ArmoredInputStream(sec)));
        if (message.Body is not MultipartEncrypted encrypted) {
            return message;
        }

        var decrypted = encrypted.Decrypt(ctx);
        var result = new MimeMessage(message.Headers);
        result.Body = decrypted;
        return result;
    }

    /// <summary>Decrypts an S/MIME encrypted message using the provided certificate.</summary>
    public static MimeMessage DecryptSmime(MimeMessage message, System.Security.Cryptography.X509Certificates.X509Certificate2 certificate) {
        if (GetEncryption(message) != EmailEncryption.SmimeEncrypted) return message;
        using var ctx = new MimeKit.Cryptography.TemporarySecureMimeContext();
        ctx.Import(certificate);
        if (message.Body is not ApplicationPkcs7Mime pkcs7) {
            return message;
        }

        var decrypted = pkcs7.Decrypt(ctx);
        var result = new MimeMessage(message.Headers);
        result.Body = decrypted;
        return result;
    }

    /// <summary>Verifies a PGP signed message using the given public key. Returns false when the content does not match its signature.</summary>
    public static bool VerifyPgpSignature(MimeMessage message, string publicKeyPath) {
        if (GetEncryption(message) != EmailEncryption.PgpSigned) return false;
        using var ctx = new EphemeralOpenPgpContext();
        using (var pub = File.OpenRead(publicKeyPath))
            ctx.Import(pub);
        if (message.Body is not MultipartSigned signed) {
            return false;
        }

        var signatures = signed.Verify(ctx);
        return signatures.Count > 0 && signatures.All(signature => signature.Verify());
    }

    /// <summary>Verifies an S/MIME signed message.</summary>
    public static bool VerifySmimeSignature(MimeMessage message, params System.Security.Cryptography.X509Certificates.X509Certificate2[] certificates) {
        if (GetEncryption(message) != EmailEncryption.SmimeSigned) return false;
        using var ctx = new MimeKit.Cryptography.TemporarySecureMimeContext();
        foreach (var cert in certificates) ctx.Import(cert);
        if (message.Body is not MultipartSigned signed) {
            return false;
        }

        var signatures = signed.Verify(ctx);
        return signatures.Count > 0 && signatures.All(signature => signature.Verify(true));
    }
}
