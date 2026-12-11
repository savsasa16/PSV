using System.Net;

namespace PsvPrint.Client.Discovery;

public sealed record HostEndpoint(
    string HostId,
    string InstanceName,
    IPAddress Address,
    ushort Port,
    string CertificateThumbprint,
    DateTimeOffset DiscoveredAt)
{
    public override string ToString() => $"{InstanceName}  ·  {Address}";
}
