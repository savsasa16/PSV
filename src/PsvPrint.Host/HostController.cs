using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PsvPrint.Host.Pairing;
using PsvPrint.Host.Printing;
using PsvPrint.Protocol;

namespace PsvPrint.Host;

public sealed class HostController
{
    private readonly HostStateStore _store;
    private readonly ConcurrentDictionary<IPAddress, (long Window, int Attempts)> _pairAttempts = new();
    private HostState _state;

    public HostController(HostStateStore? store = null)
    {
        _store = store ?? new HostStateStore();
        _state = _store.LoadOrCreate();
        var paired = _state.Clients.Select(client => new PairedClient(client.Identity, client.PairToken, client.PairedAt));
        Pairing = new PairingRegistry(paired);
        PrintQueue = new WindowsPrintQueue();
        AgreementPrivateKey = Convert.FromBase64String(_state.AgreementPrivateKey);

    }

    public PairingRegistry Pairing { get; }
    public WindowsPrintQueue PrintQueue { get; }
    public byte[] AgreementPrivateKey { get; }
    public string HostId => _state.HostId;
    public string HostName => Environment.MachineName;
    public string AgreementPublicKey => _state.AgreementPublicKey;
    public string CertificateThumbprint => _state.CertificateThumbprint;
    public string? PrinterName => _state.PrinterName;
    public string RelayUrl => _state.RelayUrl;
    public IReadOnlyList<HostClientRecord> Clients => _state.Clients;
    public ApprovalRequests Approvals { get; } = new();
    public event Action<PairedClient>? ClientPaired;



    public void SelectPrinter(string? printerName)
    {
        _state = _state with { PrinterName = printerName };
        _store.Save(_state);
    }

    public void SetRelayUrl(string url)
    {
        if (!string.IsNullOrWhiteSpace(url) &&
            (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Relay URL must be an https:// URL.", nameof(url));
        }

        _state = _state with { RelayUrl = url.Trim().TrimEnd('/') };
        _store.Save(_state);
    }

    public bool RevokeClient(string clientId)
    {
        if (!Pairing.RevokeClient(clientId)) return false;
        _state = _state with { Clients = _state.Clients.Where(client => client.Identity.DeviceId != clientId).ToArray() };
        _store.Save(_state);
        return true;
    }

        public async Task<PairingResponse> RequestConnectionAsync(ConnectionRequest request, IPAddress remoteAddress, CancellationToken cancellationToken)
    {
        var identity = request.Client;
        ValidateDeviceIdentity(identity);
        if (string.IsNullOrWhiteSpace(request.DeviceName) || request.DeviceName.Length > 80 || request.DeviceName.Any(char.IsControl))
            throw new InvalidDataException("Client name is invalid.");
        var currentWindow = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;
        foreach (var item in _pairAttempts.Where(item => item.Value.Window < currentWindow - 1).ToArray())
            _pairAttempts.TryRemove(item.Key, out _);
        if (_pairAttempts.Count >= 1024 && !_pairAttempts.ContainsKey(remoteAddress))
            throw new InvalidOperationException("Host is busy. Retry later.");
        var attempts = _pairAttempts.AddOrUpdate(remoteAddress, _ => (currentWindow, 1),
            (_, previous) => previous.Window == currentWindow ? (currentWindow, previous.Attempts + 1) : (currentWindow, 1));
        if (attempts.Attempts > 5) throw new InvalidOperationException("Too many connection requests. Wait one minute.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try { return await Approvals.WaitAsync(request, remoteAddress, timeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return new PairingResponse(false, "Host did not respond within two minutes. Request again.", HostId, null, AgreementPublicKey, HostName); }
    }

    public bool ResolveConnection(Guid id, bool approved)
    {
        PairedClient? paired = null;
        var resolved = Approvals.Resolve(id, pending =>
        {
            if (!approved) return new PairingResponse(false, "Host rejected the connection request.", HostId, null, AgreementPublicKey, HostName);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var record = new HostClientRecord(pending.Request.Client, token, DateTimeOffset.UtcNow, pending.Request.DeviceName);
            var updated = _state with { Clients = _state.Clients.Where(client => client.Identity.DeviceId != record.Identity.DeviceId).Append(record).ToArray() };
            _store.Save(updated);
            _state = updated;
            paired = new PairedClient(record.Identity, record.PairToken, record.PairedAt);
            Pairing.RegisterApproved(paired);
            return new PairingResponse(true, null, HostId, token, AgreementPublicKey, HostName);
        });
        if (paired is not null) ClientPaired?.Invoke(paired);
        return resolved;
    }

public bool TryGetClientByToken(string token, out PairedClient? client) => Pairing.TryGetClientByToken(token, out client);

    public X509Certificate2 Certificate => HostStateStore.LoadCertificate(_state);

    private static void ValidateDeviceIdentity(DeviceIdentity identity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.DeviceId);
        if (identity.DeviceId.Length > 80)
        {
            throw new InvalidDataException("Client device ID is too long.");
        }

        if (identity.SigningPublicKey.Length > 4096 || identity.AgreementPublicKey.Length > 4096) throw new InvalidDataException("Client identity key is too long.");
        var signingBytes = Convert.FromBase64String(identity.SigningPublicKey);
        var agreementBytes = Convert.FromBase64String(identity.AgreementPublicKey);
        using var signing = ECDsa.Create();
        signing.ImportSubjectPublicKeyInfo(signingBytes, out var signingRead);
        using var agreement = ECDiffieHellman.Create();
        agreement.ImportSubjectPublicKeyInfo(agreementBytes, out var agreementRead);
        if (signingRead != signingBytes.Length || agreementRead != agreementBytes.Length)
        {
            throw new InvalidDataException("Client identity key has trailing data.");
        }
    }
}

