using System.Net.WebSockets;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using PsvPrint.Host.Pairing;
using PsvPrint.Host.Printing;
using PsvPrint.Protocol;

namespace PsvPrint.Host.Jobs;

public sealed class HostPrintSocketHandler(
    string hostId,
    byte[] agreementPrivateKey,
    WindowsPrintQueue printQueue,
    Func<string?> getPrinterName)
{
    private static readonly SemaphoreSlim JobGate = new(1, 1);
    private static readonly ConcurrentDictionary<Guid, PrintJobStatus> CompletedJobs = new();
    private static readonly string SpoolDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PsvRemotePrint",
        "Spool");

    public async Task HandleAsync(WebSocket socket, PairedClient client, CancellationToken cancellationToken)
    {
        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            PrintJobHeader header;
            try
            {
                header = await PrintSocketProtocol.ReceiveHeaderAsync(socket, cancellationToken);
            }
            catch (WebSocketException)
            {
                return;
            }

            if (header.HostId != hostId || header.ClientId != client.Identity.DeviceId)
            {
                await PrintSocketProtocol.SendStatusAsync(socket,
                    new PrintJobStatus(header.JobId, PrintJobState.Failed, "This paired device cannot submit this job to this host.", DateTimeOffset.UtcNow), cancellationToken);
                continue;
            }

            await JobGate.WaitAsync(cancellationToken);
            try
            {
                if (CompletedJobs.TryGetValue(header.JobId, out var previous))
                {
                    await PrintSocketProtocol.ReceiveEncryptedPayloadAsync(socket, Stream.Null, cancellationToken);
                    await PrintSocketProtocol.SendStatusAsync(socket, previous, cancellationToken);
                    continue;
                }

                var status = await ReceiveAndPrintAsync(socket, header, client, cancellationToken);
                if (status.State is PrintJobState.Queued or PrintJobState.Completed)
                {
                    CompletedJobs[header.JobId] = status;
                    if (CompletedJobs.Count > 5_000)
                    {
                        var oldest = CompletedJobs.OrderBy(entry => entry.Value.UpdatedAt).FirstOrDefault();
                        if (oldest.Key != Guid.Empty) CompletedJobs.TryRemove(oldest.Key, out _);
                    }
                }
                await PrintSocketProtocol.SendStatusAsync(socket, status, cancellationToken);
            }
            finally { JobGate.Release(); }
        }
    }

    private async Task<PrintJobStatus> ReceiveAndPrintAsync(
        WebSocket socket,
        PrintJobHeader header,
        PairedClient client,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(SpoolDirectory);
        var encryptedPath = Path.Combine(SpoolDirectory, $"{header.JobId:N}.enc");
        var xpsPath = Path.Combine(SpoolDirectory, $"{header.JobId:N}.verified.xps");
        try
        {
            await using (var encrypted = new FileStream(encryptedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                await PrintSocketProtocol.ReceiveEncryptedPayloadAsync(socket, encrypted, cancellationToken);
                await encrypted.FlushAsync(cancellationToken);
            }

            await using (var encrypted = new FileStream(encryptedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true))
            await using (var clear = new FileStream(xpsPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, useAsync: true))
            {
                await JobCrypto.DecryptAsync(
                    encrypted,
                    clear,
                    header.JobId,
                    header.ClientId,
                    header.HostId,
                    header.Settings,
                    agreementPrivateKey,
                    Convert.FromBase64String(client.Identity.SigningPublicKey),
                    cancellationToken);
                await clear.FlushAsync(cancellationToken);
                if (clear.Length != header.ContentLength)
                {
                    throw new InvalidDataException("Print job length does not match its header.");
                }

                clear.Position = 0;
                var hash = await SHA256.HashDataAsync(clear, cancellationToken);
                if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(header.Sha256)))
                {
                    throw new InvalidDataException("Print job checksum does not match its header.");
                }

                clear.Position = 0;
                var printerName = getPrinterName();
                if (string.IsNullOrWhiteSpace(printerName))
                {
                    throw new InvalidOperationException("Select a printer on the host first.");
                }

                return await printQueue.SubmitAsync(header.JobId, printerName, clear, header.Sha256, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            Trace.TraceError("Host failed to process print job {0}: {1}", header.JobId, exception);
            var message = $"Host failed to process the print job: {FormatExceptionChain(exception)}";
            return new PrintJobStatus(header.JobId, PrintJobState.Failed, message, DateTimeOffset.UtcNow);
        }
        finally
        {
            TryDelete(encryptedPath);
            TryDelete(xpsPath);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string FormatExceptionChain(Exception exception)
    {
        var messages = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            messages.Add($"{current.GetType().Name}: {current.Message}");
        }

        return string.Join(" → ", messages);
    }
}
