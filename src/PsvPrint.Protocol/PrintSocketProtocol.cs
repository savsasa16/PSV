using System.Net.WebSockets;
using System.Text.Json;

namespace PsvPrint.Protocol;

public static class PrintSocketProtocol
{
    private const int MaxControlBytes = 16 * 1024;

    public static async Task SendHeaderAsync(WebSocket socket, PrintJobHeader header, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(header);
        if (bytes.Length > MaxControlBytes)
        {
            throw new InvalidDataException("Print job header is too large.");
        }

        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    public static async Task<PrintJobHeader> ReceiveHeaderAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var bytes = await ReceiveControlAsync(socket, WebSocketMessageType.Text, cancellationToken);
        var header = JsonSerializer.Deserialize<PrintJobHeader>(bytes)
            ?? throw new InvalidDataException("Print job header is empty.");
        header.Validate();
        return header;
    }

    public static async Task SendStatusAsync(WebSocket socket, PrintJobStatus status, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(status);
        if (bytes.Length > MaxControlBytes)
        {
            throw new InvalidDataException("Print job status is too large.");
        }

        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    public static async Task<PrintJobStatus> ReceiveStatusAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var bytes = await ReceiveControlAsync(socket, WebSocketMessageType.Text, cancellationToken);
        return JsonSerializer.Deserialize<PrintJobStatus>(bytes)
            ?? throw new InvalidDataException("Print job status is empty.");
    }

    public static async Task ReceiveEncryptedPayloadAsync(
        WebSocket socket,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        long totalBytes = 0;
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new WebSocketException("Peer closed before the encrypted job completed.");
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                throw new InvalidDataException("Expected an encrypted binary print job.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, result.Count), cancellationToken);
            totalBytes += result.Count;
            if (totalBytes > ProtocolConstants.MaxPrintJobBytes + 1024 * 1024)
            {
                throw new InvalidDataException("Encrypted print job exceeds the size limit.");
            }

            if (result.EndOfMessage)
            {
                return;
            }
        }
    }

    public static async Task SendEncryptedPayloadAsync(
        WebSocket socket,
        Stream source,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            var isLast = read == 0;
            await socket.SendAsync(buffer.AsMemory(0, read), WebSocketMessageType.Binary, isLast, cancellationToken);
            if (isLast)
            {
                return;
            }
        }
    }

    private static async Task<byte[]> ReceiveControlAsync(
        WebSocket socket,
        WebSocketMessageType expectedType,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var result = await socket.ReceiveAsync(chunk, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new WebSocketException("Peer closed the connection.");
            }

            if (result.MessageType != expectedType)
            {
                throw new InvalidDataException($"Expected a {expectedType} WebSocket message.");
            }

            if (buffer.Length + result.Count > MaxControlBytes)
            {
                throw new InvalidDataException("Control message exceeds the size limit.");
            }

            buffer.Write(chunk, 0, result.Count);
            if (result.EndOfMessage)
            {
                return buffer.ToArray();
            }
        }
    }
}
