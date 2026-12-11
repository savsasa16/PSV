using System.IO;
using System.IO.Compression;
using System.Printing;
using System.Security.Cryptography;
using System.Threading;
using System.Diagnostics;
using System.Xml.Linq;
using System.Windows.Xps.Packaging;
using PsvPrint.Protocol;
using PsvJobStatus = PsvPrint.Protocol.PrintJobStatus;

namespace PsvPrint.Host.Printing;

public sealed class WindowsPrintQueue
{
    public IReadOnlyList<PrinterOption> GetInstalledPrinters()
    {
        using var server = new LocalPrintServer();
        var defaultName = server.DefaultPrintQueue?.FullName;

        return server.GetPrintQueues()
            .Select(queue =>
            {
                queue.Refresh();
                return new PrinterOption(
                    queue.FullName,
                    string.Equals(queue.FullName, defaultName, StringComparison.OrdinalIgnoreCase),
                    queue.QueueStatus);
            })
            .OrderByDescending(option => option.IsDefault)
            .ThenBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<PsvJobStatus> SubmitAsync(
        Guid jobId,
        string printerName,
        Stream xps,
        string expectedSha256,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);
        ArgumentNullException.ThrowIfNull(xps);
        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("Job ID must not be empty.", nameof(jobId));
        }

        if (expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Expected SHA-256 must contain 64 hexadecimal characters.", nameof(expectedSha256));
        }

        var spoolDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PsvRemotePrint",
            "Spool");
        Directory.CreateDirectory(spoolDirectory);
        var documentPath = Path.Combine(spoolDirectory, $"{jobId:N}.xps");
        var convertedPath = Path.Combine(spoolDirectory, $"{jobId:N}.msxps.xps");

        try
        {
            var actualSha256 = await CopyAndHashAsync(xps, documentPath, cancellationToken);
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actualSha256),
                    Convert.FromHexString(expectedSha256)))
            {
                throw new InvalidDataException("Print job checksum does not match.");
            }

            ValidateXps(documentPath);
            if (IsOpenXps(documentPath))
            {
                await ConvertOpenXpsAsync(documentPath, convertedPath, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return await RunOnStaThreadAsync(() => SubmitFile(jobId, printerName,
                File.Exists(convertedPath) ? convertedPath : documentPath));
        }
        finally
        {
            TryDelete(documentPath);
            TryDelete(convertedPath);
        }
    }

    private static async Task<string> CopyAndHashAsync(Stream source, string destinationPath, CancellationToken cancellationToken)
    {
        using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long total = 0;

        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > ProtocolConstants.MaxPrintJobBytes)
            {
                throw new InvalidDataException("Print job exceeds the 100 MiB limit.");
            }

            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        if (total == 0)
        {
            throw new InvalidDataException("Print job is empty.");
        }

        await output.FlushAsync(cancellationToken);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void ValidateXps(string documentPath)
    {
        using var archive = ZipFile.OpenRead(documentPath);
        if (archive.GetEntry("[Content_Types].xml") is null ||
            archive.GetEntry("FixedDocumentSequence.fdseq") is null)
        {
            throw new InvalidDataException("Print job is not a valid XPS document.");
        }
    }

    private static PsvJobStatus SubmitFile(Guid jobId, string printerName, string documentPath)
    {
        using (var document = new XpsDocument(documentPath, FileAccess.Read))
        {
            if (document.GetFixedDocumentSequence() is null)
                throw new InvalidDataException("Host could not read the XPS document sequence after format validation.");
        }
        using var server = new LocalPrintServer();
        using var queue = server.GetPrintQueue(printerName);
        queue.Refresh();

        if ((queue.QueueStatus & (PrintQueueStatus.Offline | PrintQueueStatus.Error)) != 0)
        {
            return new PsvJobStatus(jobId, PrintJobState.Failed, "Selected printer is offline or in an error state.", DateTimeOffset.UtcNow);
        }

        var job = queue.AddJob($"PSV-{jobId:N}", documentPath, fastCopy: false);
        job.Refresh();
        var message = job.JobStatus.HasFlag(System.Printing.PrintJobStatus.Error)
            ? "Windows accepted the job with a printer error."
            : "Job submitted to the host printer queue.";

        return new PsvJobStatus(jobId, PrintJobState.Queued, message, DateTimeOffset.UtcNow);
    }

    private static bool IsOpenXps(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entry = archive.GetEntry("_rels/.rels")
            ?? throw new InvalidDataException("XPS package has no root relationships.");
        using var stream = entry.Open();
        var relationships = XDocument.Load(stream);
        return relationships.Root?.Elements().Any(element =>
            (string?)element.Attribute("Type") == "http://schemas.openxps.org/oxps/v1.0/fixedrepresentation") == true;
    }

    private static async Task ConvertOpenXpsAsync(string input, string output, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "PsvPrint.XpsConvert.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(input);
        start.ArgumentList.Add(output);
        using var process = Process.Start(start) ?? throw new IOException("Cannot start Windows XPS converter.");
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        var error = await errorTask;
        if (process.ExitCode != 0 || !File.Exists(output))
            throw new InvalidDataException($"OpenXPS conversion failed: {error}");
    }

    private static Task<T> RunOnStaThreadAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { completion.TrySetResult(action()); }
            catch (Exception exception) { completion.TrySetException(exception); }
        })
        {
            IsBackground = true,
            Name = "PSV Windows Print Worker"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A later cleanup pass can remove an in-use temporary job file.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep the print result; cleanup will retry on a later pass.
        }
    }
}
