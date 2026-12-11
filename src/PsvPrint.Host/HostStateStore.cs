using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using PsvPrint.Protocol;

namespace PsvPrint.Host;

public sealed record HostClientRecord(DeviceIdentity Identity, string PairToken, DateTimeOffset PairedAt, string? DeviceName = null)
{
    public string DisplayName => string.IsNullOrWhiteSpace(DeviceName) ? Identity.DeviceId : DeviceName;
}

public sealed record HostState(
    string HostId,
    string AgreementPrivateKey,
    string AgreementPublicKey,
    string CertificatePfx,
    string CertificatePassword,
    string CertificateThumbprint,
    string? PrinterName,
    string RelayUrl,
    IReadOnlyList<HostClientRecord> Clients);

public sealed class HostStateStore
{
    private const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";

    private readonly string _path;

    public HostStateStore(string? stateDirectory = null)
    {
        _path = Path.Combine(stateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsvRemotePrint"), "host-state.bin");
    }

    public HostState LoadOrCreate()
    {
        if (File.Exists(_path))
        {
            var protectedBytes = File.ReadAllBytes(_path);
            var existingState = JsonSerializer.Deserialize<HostState>(WindowsDataProtection.Unprotect(protectedBytes))
                ?? throw new InvalidDataException("Host configuration is empty.");
            if (HasServerAuthenticationCertificate(existingState)) return existingState;

            var renewedCertificate = CreateServerCertificate();
            existingState = existingState with
            {
                CertificatePfx = renewedCertificate.Pfx,
                CertificatePassword = renewedCertificate.Password,
                CertificateThumbprint = renewedCertificate.Thumbprint
            };
            Save(existingState);
            return existingState;
        }

        using var agreement = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var certificate = CreateServerCertificate();

        var state = new HostState(
            Guid.NewGuid().ToString("N"),
            Convert.ToBase64String(agreement.ExportPkcs8PrivateKey()),
            Convert.ToBase64String(agreement.ExportSubjectPublicKeyInfo()),
            certificate.Pfx,
            certificate.Password,
            certificate.Thumbprint,
            null,
            string.Empty,
            Array.Empty<HostClientRecord>());
        Save(state);
        return state;
    }

    public void Save(HostState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var serialized = JsonSerializer.SerializeToUtf8Bytes(state);
        var protectedBytes = WindowsDataProtection.Protect(serialized);
        var temporaryPath = _path + ".tmp";
        File.WriteAllBytes(temporaryPath, protectedBytes);
        File.Move(temporaryPath, _path, overwrite: true);
        CryptographicOperations.ZeroMemory(serialized);
    }

    public static X509Certificate2 LoadCertificate(HostState state) => X509CertificateLoader.LoadPkcs12(
        Convert.FromBase64String(state.CertificatePfx),
        state.CertificatePassword,
        X509KeyStorageFlags.UserKeySet);

    private static bool HasServerAuthenticationCertificate(HostState state)
    {
        using var certificate = LoadCertificate(state);
        foreach (var extension in certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>())
        {
            foreach (Oid usage in extension.EnhancedKeyUsages)
            {
                if (usage.Value == ServerAuthenticationOid) return true;
            }
        }

        return false;
    }

    private static (string Pfx, string Password, string Thumbprint) CreateServerCertificate()
    {
        using var rsa = RSA.Create(2048);
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var request = new CertificateRequest($"CN=PSV-{Environment.MachineName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: true));
        var extendedKeyUsages = new OidCollection { new Oid(ServerAuthenticationOid) };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(extendedKeyUsages, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(5));
        var pfx = certificate.Export(X509ContentType.Pfx, password);
        return (Convert.ToBase64String(pfx), password, certificate.GetCertHashString(HashAlgorithmName.SHA256));
    }
}
