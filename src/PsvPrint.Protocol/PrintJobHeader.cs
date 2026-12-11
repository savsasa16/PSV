namespace PsvPrint.Protocol;

public sealed record PrintJobHeader(
    Guid JobId,
    string HostId,
    string ClientId,
    string ContentType,
    long ContentLength,
    string Sha256,
    PrintSettings? Settings)
{
    public void Validate()
    {
        if (JobId == Guid.Empty)
        {
            throw new InvalidDataException("A print job must have a non-empty ID.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(HostId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ClientId);

        if (!string.Equals(ContentType, ProtocolConstants.XpsMediaType, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unsupported print document type: {ContentType}.");
        }

        if (ContentLength is <= 0 or > ProtocolConstants.MaxPrintJobBytes)
        {
            throw new InvalidDataException("Print job size must be between 1 byte and 100 MiB.");
        }

        if (Sha256.Length != 64 || !Sha256.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("Print job SHA-256 must contain 64 hexadecimal characters.");
        }

        Settings?.Validate();
    }
}
