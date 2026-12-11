using System.Security.Cryptography;
using System.Text.Json;
using PsvPrint.Protocol;

namespace PsvPrint.Client;

public sealed record PairedHostRecord(
    string HostId,
    string HostName,
    string Address,
    ushort Port,
    string CertificateThumbprint,
    string AgreementPublicKey,
    string PairToken,
    string RelayUrl,
    DateTimeOffset PairedAt);

public sealed record ClientState(
    string DeviceId,
    string SigningPrivateKey,
    string SigningPublicKey,
    string AgreementPrivateKey,
    string AgreementPublicKey,
    IReadOnlyList<PairedHostRecord> Hosts,
    string? QueueHostId = null)
{
    public ClientState WithoutHost(string hostId) => this with
    {
        Hosts = Hosts.Where(host => host.HostId != hostId).ToArray(),
        QueueHostId = QueueHostId == hostId ? null : QueueHostId
    };
}

public sealed class ClientStateStore
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PsvRemotePrint",
        "client-state.bin");

    public ClientState LoadOrCreate()
    {
        if (File.Exists(_path))
        {
            return JsonSerializer.Deserialize<ClientState>(WindowsDataProtection.Unprotect(File.ReadAllBytes(_path)))
                ?? throw new InvalidDataException("Client configuration is empty.");
        }

        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var agreement = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var state = new ClientState(
            Guid.NewGuid().ToString("N"),
            Convert.ToBase64String(signing.ExportPkcs8PrivateKey()),
            Convert.ToBase64String(signing.ExportSubjectPublicKeyInfo()),
            Convert.ToBase64String(agreement.ExportPkcs8PrivateKey()),
            Convert.ToBase64String(agreement.ExportSubjectPublicKeyInfo()),
            Array.Empty<PairedHostRecord>());
        Save(state);
        return state;
    }

    public void Save(ClientState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var serialized = JsonSerializer.SerializeToUtf8Bytes(state);
        var protectedBytes = WindowsDataProtection.Protect(serialized);
        var temporaryPath = _path + ".tmp";
        File.WriteAllBytes(temporaryPath, protectedBytes);
        File.Move(temporaryPath, _path, overwrite: true);
        CryptographicOperations.ZeroMemory(serialized);
    }
}
