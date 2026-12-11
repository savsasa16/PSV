using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using PsvPrint.Client.Discovery;
using PsvPrint.Protocol;

namespace PsvPrint.Client;
public sealed class PairingClient
{
    public async Task<HostInformation> GetHostInformationAsync(HostEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        using var client = CreateHttpClient(endpoint.CertificateThumbprint);
        var response = await client.GetFromJsonAsync<HostInformation>(BuildBaseUri(endpoint) + "/api/info", cancellationToken) ?? throw new InvalidDataException("Host did not return identity information.");
        if (response.HostId != endpoint.HostId || !string.Equals(response.CertificateThumbprint, endpoint.CertificateThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            throw new AuthenticationException("The discovered host identity does not match its TLS certificate.");
        }

        return response;
    }

    public async Task<PairingResponse> RequestConnectionAsync(HostEndpoint endpoint, string deviceName, DeviceIdentity clientIdentity, CancellationToken cancellationToken = default)
    {
        using var client = CreateHttpClient(endpoint.CertificateThumbprint);
        using var response = await client.PostAsJsonAsync(BuildBaseUri(endpoint) + "/api/pair/request", new ConnectionRequest(clientIdentity, deviceName), cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException(PsvPrint.Desktop.UiLanguage.Get("T013"));
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(PsvPrint.Desktop.UiLanguage.Get("T012", (int)response.StatusCode));
        var result = await response.Content.ReadFromJsonAsync<PairingResponse>(cancellationToken: cancellationToken) ?? throw new InvalidDataException("Host did not return a pairing result.");
        if (!response.IsSuccessStatusCode || !result.Success || result.PairToken is null)
        {
            throw new InvalidOperationException($"Pairing failed: {result.Error ?? response.StatusCode.ToString()}.");
        }

        return result;
    }

    private static HttpClient CreateHttpClient(string thumbprint)
    {
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate is not null && string.Equals(certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256), thumbprint, StringComparison.OrdinalIgnoreCase)
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(135)
        };
    }

    private static string BuildBaseUri(HostEndpoint endpoint) => new UriBuilder(Uri.UriSchemeHttps, endpoint.Address.ToString(), endpoint.Port).Uri.ToString().TrimEnd('/');
}
