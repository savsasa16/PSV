namespace PsvPrint.Protocol;

public enum PrintJobState
{
    Accepted,
    Queued,
    Printing,
    Completed,
    Failed
}

public sealed record PrintJobStatus(
    Guid JobId,
    PrintJobState State,
    string? Message,
    DateTimeOffset UpdatedAt);
