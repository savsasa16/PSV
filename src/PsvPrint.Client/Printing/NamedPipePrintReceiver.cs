using System.IO.Compression;
using System.IO.Pipes;
using PsvPrint.Protocol;

namespace PsvPrint.Client.Printing;

public sealed class NamedPipePrintReceiver(
    Func<string, CancellationToken, Task<PrintJobStatus>> submitJob,
    Action<string> reportStatus) : IAsyncDisposable
{
    public const string PipeName = "PsvRemotePrintV1";
    private static readonly string SpoolDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PsvRemotePrint",
        "ClientSpool");

    private readonly CancellationTokenSource _cancellation = new();
    private Task? _worker;

    public void Start()
    {
        if (_worker is not null) return;
        _worker = ListenAsync(_cancellation.Token);
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Cancel();
        if (_worker is not null)
        {
            try { await _worker; }
            catch (OperationCanceledException) { }
        }
        _cancellation.Dispose();
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(SpoolDirectory);
        reportStatus($@"Local print pipe ready: \\.\pipe\{PipeName}");

        while (!cancellationToken.IsCancellationRequested)
        {
            string? jobPath = null;
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    inBufferSize: 64 * 1024,
                    outBufferSize: 64 * 1024);
                await pipe.WaitForConnectionAsync(cancellationToken);

                jobPath = Path.Combine(SpoolDirectory, $"{Guid.NewGuid():N}.xps");
                await using (var output = new FileStream(jobPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
                {
                    await CopyBoundedAsync(pipe, output, cancellationToken);
                    await output.FlushAsync(cancellationToken);
                }

                ValidateXps(jobPath);
                var result = await submitJob(jobPath, cancellationToken);
                reportStatus($"Windows print queue: {result.State} — {result.Message}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                reportStatus($"Local print job failed: {exception.Message}");
            }
            finally
            {
                if (jobPath is not null) TryDelete(jobPath);
            }
        }
    }

    private static async Task CopyBoundedAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        long totalBytes = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            totalBytes += read;
            if (totalBytes > ProtocolConstants.MaxPrintJobBytes)
            {
                throw new InvalidDataException("Windows print job exceeds the 100 MiB limit.");
            }
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        if (totalBytes == 0) throw new InvalidDataException("Windows print job is empty.");
    }

    private static void ValidateXps(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.GetEntry("[Content_Types].xml") is null || archive.GetEntry("FixedDocumentSequence.fdseq") is null)
        {
            throw new InvalidDataException("The Windows queue did not send a valid XPS document. Check the selected inbox XPS printer driver.");
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
