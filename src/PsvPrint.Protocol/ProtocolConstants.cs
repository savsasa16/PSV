namespace PsvPrint.Protocol;

public static class ProtocolConstants
{
    public const int CurrentVersion = 1;
    public const int MaxPrintJobBytes = 100 * 1024 * 1024;
    public const int PairingCodeLifetimeMinutes = 10;
    public const int EncryptionChunkBytes = 64 * 1024;
    public const string XpsMediaType = "application/vnd.ms-xpsdocument";
    public const string LanServiceType = "_psvprint._tcp";
    public const ushort HostPort = 38659;
}
