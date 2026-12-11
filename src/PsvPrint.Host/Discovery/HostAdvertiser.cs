using System.Net;
using Haukcode.Mdns;
using PsvPrint.Protocol;

namespace PsvPrint.Host.Discovery;

public sealed class HostAdvertiser : IDisposable
{
    private readonly MdnsAdvertiser _advertiser;

    public HostAdvertiser(string deviceId, ushort port, string certificateThumbprint, string? hostName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentOutOfRangeException.ThrowIfZero(port);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateThumbprint);

        var properties = new Dictionary<string, string>
        {
            ["v"] = "1",
            ["id"] = deviceId,
            ["cert"] = certificateThumbprint
        };

        var profile = new ServiceProfile(
            $"PSV-{deviceId[..Math.Min(deviceId.Length, 8)]}",
            ProtocolConstants.LanServiceType,
            port,
            properties,
            hostName ?? Dns.GetHostName());

        _advertiser = new MdnsAdvertiser(profile);
    }

    public void Start() => _advertiser.Start();

    public void Dispose() => _advertiser.Dispose();
}
