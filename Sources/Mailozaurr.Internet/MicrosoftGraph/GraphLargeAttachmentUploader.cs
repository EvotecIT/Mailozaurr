namespace Mailozaurr;

/// <summary>Uploads decoded Graph attachments using the shared draft upload implementation.</summary>
public static class GraphLargeAttachmentUploader {
    /// <summary>Uploads decoded attachments to an existing draft message.</summary>
    /// <returns>Error text when Graph rejects the upload or its session response is invalid; otherwise null.</returns>
    public static Task<string?> UploadAsync(HttpClient client, string accessToken, string messageId,
        IReadOnlyList<DecodedMimeAttachment> attachments, CancellationToken cancellationToken = default) =>
        UploadAsync(MicrosoftCloud.Global, client, accessToken, messageId, attachments, cancellationToken);

    /// <summary>Uploads decoded attachments to an existing draft message, in the given Microsoft 365 cloud.</summary>
    /// <param name="cloud">Cloud that issued the token.</param>
    /// <param name="client">HTTP client for the requests. It stays open. It must not follow redirects, because a redirect could take the attachment to another host.</param>
    /// <param name="accessToken">Microsoft Graph access token.</param>
    /// <param name="messageId">Identifier of the draft in the signed-in mailbox.</param>
    /// <param name="attachments">Attachments to upload.</param>
    /// <param name="cancellationToken">Cancels the upload.</param>
    /// <returns>Error text when Graph rejects the upload or its session response is invalid; otherwise null.</returns>
    public static async Task<string?> UploadAsync(MicrosoftCloud cloud, HttpClient client, string accessToken, string messageId,
        IReadOnlyList<DecodedMimeAttachment> attachments, CancellationToken cancellationToken = default) {
        if (client == null) throw new ArgumentNullException(nameof(client));
        if (string.IsNullOrWhiteSpace(accessToken)) throw new ArgumentException("accessToken is required.", nameof(accessToken));
        if (string.IsNullOrWhiteSpace(messageId)) throw new ArgumentException("messageId is required.", nameof(messageId));
        if (attachments == null) throw new ArgumentNullException(nameof(attachments));
        using var graph = new GraphApiClient(client, new OAuthCredential { AccessToken = accessToken, Cloud = cloud }, MicrosoftCloudEndpoints.For(cloud).GraphBaseAddress);
        foreach (var attachment in attachments) {
            if (attachment == null) continue;
            cancellationToken.ThrowIfCancellationRequested();
            if (attachment.Length <= 0) return $"Graph upload failed: attachment '{attachment.Name}' has no content.";
            try {
                var session = await graph.CreateAttachmentUploadSessionAsync(messageId,
                    new GraphAttachmentItem("file", attachment.Name, attachment.Length) {
                        ContentType = attachment.ContentType, IsInline = attachment.IsInline, ContentId = attachment.ContentId
                    }, cancellationToken: cancellationToken).ConfigureAwait(false);
                await GraphMimeMessageSender.UploadAttachmentAsync(graph, session, attachment, cancellationToken).ConfigureAwait(false);
            } catch (GraphApiException exception) {
                return $"Graph upload failed (HTTP {(int)exception.StatusCode}) for '{attachment.Name}': {exception.Message}";
            } catch (InvalidDataException exception) {
                return $"Graph upload session creation failed: {exception.Message}";
            }
        }
        return null;
    }
}
