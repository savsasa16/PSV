using System.Collections.Concurrent;
using System.Net;
using Haukcode.Mdns;
using PsvPrint.Protocol;

namespace PsvPrint.Client.Discovery;

public sealed class HostDiscovery : IDisposable
{
    private readonly MdnsBrowser _browser;
    private readonly ConcurrentDictionary<string, HostEndpoint> _hosts = new(StringComparer.Ordinal);
    private bool _started;

    public HostDiscovery()
    {
        _browser = new MdnsBrowser(ProtocolConstants.LanServiceType, acceptResponsesFromAnyPort: false);
        _browser.ServiceFound += OnServiceFound;
        _browser.ServiceLost += OnServiceLost;
    }

    public event Action<HostEndpoint>? HostFound;
    public event Action<string>? HostLost;

    public IReadOnlyCollection<HostEndpoint> Hosts => _hosts.Values.ToArray();

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _started = true;
        _browser.Start();
    }

    private bool _disposed;

    private void OnServiceFound(ServiceProfile profile)
    {
        if (!profile.Properties.TryGetValue("id", out var hostId) ||
            !profile.Properties.TryGetValue("v", out var version) ||
            !profile.Properties.TryGetValue("cert", out var certificateThumbprint) ||
            version != "1" ||
            string.IsNullOrWhiteSpace(hostId) ||
            profile.Port == 0)
        {
            return;
        }

        var address = profile.Addresses.FirstOrDefault(IsUsableAddress);
        if (address is null)
        {
            return;
        }

        var endpoint = new HostEndpoint(hostId, profile.InstanceName, address, profile.Port, certificateThumbprint, DateTimeOffset.UtcNow);
        _hosts[profile.InstanceName] = endpoint;
        HostFound?.Invoke(endpoint);
    }

    private void OnServiceLost(ServiceProfile profile)
    {
        if (_hosts.TryRemove(profile.InstanceName, out var endpoint))
        {
            HostLost?.Invoke(endpoint.HostId);
        }
    }

    private static bool IsUsableAddress(IPAddress address) =>
        !IPAddress.IsLoopback(address) &&
        !address.IsIPv6LinkLocal &&
        !address.IsIPv6Multicast &&
        !address.Equals(IPAddress.Any) &&
        !address.Equals(IPAddress.IPv6Any);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _browser.ServiceFound -= OnServiceFound;
        _browser.ServiceLost -= OnServiceLost;
        _browser.Dispose();
    }
}
