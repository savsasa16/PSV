using System.Net.WebSockets;
using PsvPrint.Host.Pairing;
using PsvPrint.Host.Printing;

namespace PsvPrint.Host.Jobs;

public sealed class RelayPrintManager(
    HostController controller,
    WindowsPrintQueue printQueue) : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CancellationTokenSource> _workers = new(StringComparer.Ordinal);

    public void Refresh()
    {
        var url = controller.RelayUrl;
        var records = controller.Clients;
        lock (_gate)
        {
            foreach (var cancellation in _workers.Values)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }
            _workers.Clear();

            if (string.IsNullOrWhiteSpace(url))
            {
                return;
            }

            foreach (var record in records)
            {
                if (_workers.ContainsKey(record.Identity.DeviceId))
                {
                    continue;
                }

                var cancellation = new CancellationTokenSource();
                _workers.Add(record.Identity.DeviceId, cancellation);
                _ = RunWorkerAsync(url, record, cancellation.Token);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource[] cancellations;
        lock (_gate)
        {
            cancellations = _workers.Values.ToArray();
            _workers.Clear();
        }

        foreach (var cancellation in cancellations)
        {
            cancellation.Cancel();
            cancellation.Dispose();
        }
        await Task.CompletedTask;
    }

    private async Task RunWorkerAsync(string relayUrl, HostClientRecord record, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(relayUrl, UriKind.Absolute, out var httpsUri) || httpsUri.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        var relayUri = new UriBuilder(httpsUri) { Scheme = Uri.UriSchemeWss, Path = "/relay", Query = "role=host" }.Uri;
        var pairedClient = new PairedClient(record.Identity, record.PairToken, record.PairedAt);
        var handler = new HostPrintSocketHandler(
            controller.HostId,
            controller.AgreementPrivateKey,
            printQueue,
            () => controller.PrinterName);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var socket = new ClientWebSocket();
                socket.Options.SetRequestHeader("Authorization", $"Bearer {record.PairToken}");
                await socket.ConnectAsync(relayUri, cancellationToken);
                await handler.HandleAsync(socket, pairedClient, cancellationToken);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is WebSocketException or HttpRequestException or IOException or TimeoutException)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}
