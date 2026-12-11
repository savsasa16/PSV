using System.Security.Cryptography;
using PsvPrint.Protocol;

namespace PsvPrint.Host.Pairing;

public sealed class PairingRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<string, PairingCode> _pendingCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PairedClient> _pairedClients = new(StringComparer.Ordinal);

    public PairingRegistry(IEnumerable<PairedClient>? existingClients = null)
    {
        if (existingClients is null)
        {
            return;
        }

        foreach (var client in existingClients)
        {
            _pairedClients[client.Identity.DeviceId] = client;
        }
    }

    public PairingCode CreateCode(DateTimeOffset now)
    {
        lock (_gate)
        {
            PurgeExpiredCodes(now);
            _pendingCodes.Clear();
            PairingCode code;
            do
            {
                code = PairingCode.Create(now);
            }
            while (_pendingCodes.ContainsKey(code.Value));

            _pendingCodes.Add(code.Value, code);
            return code;
        }
    }

    public PairingResult TryPair(string code, DeviceIdentity client, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(client.DeviceId);

        lock (_gate)
        {
            if (!_pendingCodes.TryGetValue(code, out var pending))
            {
                return new PairingResult(PairingOutcome.InvalidCode);
            }

            _pendingCodes.Remove(code);
            if (!pending.IsValidAt(now))
            {
                return new PairingResult(PairingOutcome.ExpiredCode);
            }

            if (_pairedClients.ContainsKey(client.DeviceId))
            {
                return new PairingResult(PairingOutcome.AlreadyPaired);
            }

            var pairedClient = new PairedClient(client, CreatePairToken(), now);
            _pairedClients.Add(client.DeviceId, pairedClient);
            return new PairingResult(PairingOutcome.Paired, pairedClient);
        }
    }

    public IReadOnlyCollection<PairedClient> GetPairedClients()
    {
        lock (_gate)
        {
            return _pairedClients.Values.ToArray();
        }
    }

    public bool TryGetClient(string clientId, out PairedClient? client)
    {
        lock (_gate)
        {
            return _pairedClients.TryGetValue(clientId, out client);
        }
    }

    public bool TryGetClientByToken(string token, out PairedClient? client)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        lock (_gate)
        {
            client = _pairedClients.Values.FirstOrDefault(candidate => FixedTokenEquals(candidate.RelayPairToken, token));
            return client is not null;
        }
    }

    public bool RevokeClient(string clientId)
    {
        lock (_gate)
        {
            return _pairedClients.Remove(clientId);
        }
    }

    public void RegisterApproved(PairedClient client)
    {
        lock (_gate) _pairedClients[client.Identity.DeviceId] = client;
    }

    private void PurgeExpiredCodes(DateTimeOffset now)
    {
        foreach (var expired in _pendingCodes.Where(entry => !entry.Value.IsValidAt(now)).Select(entry => entry.Key).ToArray())
        {
            _pendingCodes.Remove(expired);
        }
    }

    private static string CreatePairToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static bool FixedTokenEquals(string left, string right)
    {
        var leftBytes = System.Text.Encoding.ASCII.GetBytes(left);
        var rightBytes = System.Text.Encoding.ASCII.GetBytes(right);
        return leftBytes.Length == rightBytes.Length && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
