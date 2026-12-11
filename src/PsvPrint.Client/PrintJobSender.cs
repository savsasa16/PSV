using System.Net.WebSockets;
using System.Security.Cryptography;
using PsvPrint.Protocol;

namespace PsvPrint.Client;

public sealed class PrintJobSender
{
    public async Task<PrintJobStatus> SendDirectAsync(
        string xpsPath,
        ClientState client,
        PairedHostRecord host,
        PrintSettings? settings,
        CancellationToken cancellationToken = default)
    {
        var uri = new UriBuilder(Uri.UriSchemeWss, host.Address, host.Port, "/api/print").Uri;
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {host.PairToken}");
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && string.Equals(certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256), host.CertificateThumbprint, StringComparison.OrdinalIgnoreCase);
        await SendAsync(socket, uri, xpsPath, client, host, settings, cancellationToken);
        return await PrintSocketProtocol.ReceiveStatusAsync(socket, cancellationToken);
    }

    public async Task<PrintJobStatus> SendRelayAsync(
        string xpsPath,
        ClientState client,
        PairedHostRecord host,
        PrintSettings? settings,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(host.RelayUrl, UriKind.Absolute, out var relayUri) || relayUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Configure an https:// relay URL for this paired host first.");
        }

        var builder = new UriBuilder(relayUri) { Scheme = Uri.UriSchemeWss, Path = "/relay", Query = "role=client" };
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {host.PairToken}");
        await SendAsync(socket, builder.Uri, xpsPath, client, host, settings, cancellationToken);
        return await PrintSocketProtocol.ReceiveStatusAsync(socket, cancellationToken);
    }

    private static async Task SendAsync(
        ClientWebSocket socket,
        Uri uri,
        string xpsPath,
        ClientState client,
        PairedHostRecord host,
        PrintSettings? settings,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(xpsPath);
        if (!info.Exists || info.Length is <= 0 or > ProtocolConstants.MaxPrintJobBytes)
        {
            throw new InvalidDataException("Choose an XPS file between 1 byte and 100 MiB.");
        }

        var jobId = Guid.NewGuid();
        await using var source = new FileStream(xpsPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        var hash = await SHA256.HashDataAsync(source, cancellationToken);
        source.Position = 0;
        var header = new PrintJobHeader(
            jobId,
            host.HostId,
            client.DeviceId,
            ProtocolConstants.XpsMediaType,
            source.Length,
            Convert.ToHexString(hash),
            settings);
        header.Validate();

        var temporaryPath = Path.Combine(Path.GetTempPath(), $"psv-{jobId:N}.enc");
        try
        {
            await using (var encrypted = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            using (var signingKey = ECDsa.Create())
            {
                signingKey.ImportPkcs8PrivateKey(Convert.FromBase64String(client.SigningPrivateKey), out _);
                await JobCrypto.EncryptAsync(
                    source,
                    encrypted,
                    jobId,
                    client.DeviceId,
                    host.HostId,
                    settings,
                    Convert.FromBase64String(host.AgreementPublicKey),
                    signingKey,
                    cancellationToken);
                await encrypted.FlushAsync(cancellationToken);
            }

            await socket.ConnectAsync(uri, cancellationToken);
            await PrintSocketProtocol.SendHeaderAsync(socket, header, cancellationToken);
            await using var payload = new FileStream(temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
            await PrintSocketProtocol.SendEncryptedPayloadAsync(socket, payload, cancellationToken);
        }
        finally
        {
            try { File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
