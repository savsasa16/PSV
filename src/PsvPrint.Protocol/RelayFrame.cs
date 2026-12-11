namespace PsvPrint.Protocol;

public enum RelayFrameType
{
    RegisterHost,
    RegisterClient,
    PairRequest,
    PairApproved,
    JobHeader,
    JobChunk,
    JobAccepted,
    JobStatus,
    CancelJob,
    Heartbeat,
    Error
}

public sealed record RelayFrame(
    int Version,
    Guid MessageId,
    RelayFrameType Type,
    string DeviceId,
    string? HostId = null,
    Guid? JobId = null,
    string? Payload = null);
