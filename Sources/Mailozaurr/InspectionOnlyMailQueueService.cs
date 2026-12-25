namespace Mailozaurr;

/// <summary>Reads and removes queued messages but refuses to send them, so an in-memory inbox never leads to real mail.</summary>
internal sealed class InspectionOnlyMailQueueService(IMailQueueService queue) : IMailQueueService {
    public Task<IReadOnlyList<QueuedMessageSummary>> ListAsync(CancellationToken cancellationToken = default) => queue.ListAsync(cancellationToken);

    public Task<IReadOnlyList<QueuedMessageCompact>> ListCompactAsync(CancellationToken cancellationToken = default) => queue.ListCompactAsync(cancellationToken);

    public Task<QueuedMessageSummary?> GetAsync(string messageId, CancellationToken cancellationToken = default) => queue.GetAsync(messageId, cancellationToken);

    public Task<QueuedMessageCompact?> GetCompactAsync(string messageId, CancellationToken cancellationToken = default) =>
        queue.GetCompactAsync(messageId, cancellationToken);

    public Task<IReadOnlyList<QueuedMessageSummary>> ListDeadLettersAsync(CancellationToken cancellationToken = default) => queue.ListDeadLettersAsync(cancellationToken);

    public Task<QueuedMessageSummary?> GetDeadLetterAsync(string messageId, CancellationToken cancellationToken = default) =>
        queue.GetDeadLetterAsync(messageId, cancellationToken);

    public Task<OperationResult> RemoveDeadLetterAsync(string messageId, CancellationToken cancellationToken = default) =>
        queue.RemoveDeadLetterAsync(messageId, cancellationToken);

    public Task<OperationResult> RemoveAsync(string messageId, CancellationToken cancellationToken = default) => queue.RemoveAsync(messageId, cancellationToken);

    public Task<QueueProcessResult> ProcessAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The pending-message queue can't be processed with an in-memory inbox.");
}
