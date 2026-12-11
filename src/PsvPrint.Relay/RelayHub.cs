using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace PsvPrint.Relay;

public enum RelayPeerRole
{
    Host,
    Client
}

public sealed class RelayHub
{
    private readonly ConcurrentDictionary<string, RelayPairSession> _sessions = new(StringComparer.Ordinal);

    public async Task JoinAsync(
        string pairToken,
        RelayPeerRole role,
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        if (!IsValidPairToken(pairToken))
        {
            throw new ArgumentException("Pair token is invalid.", nameof(pairToken));
        }

        var session = _sessions.GetOrAdd(pairToken, static _ => new RelayPairSession());
        if (!session.TryAdd(role, socket))
        {
            throw new InvalidOperationException("A peer of this role is already connected for the pair.");
        }

        try
        {
            await session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken);
            var peerSocket = session.GetPeer(role);
            await PumpAsync(socket, peerSocket, cancellationToken);
        }
        finally
        {
            await session.CloseAsync();
            ((ICollection<KeyValuePair<string, RelayPairSession>>)_sessions)
                .Remove(new KeyValuePair<string, RelayPairSession>(pairToken, session));
        }
    }

    public static bool IsValidPairToken(string pairToken)
    {
        if (pairToken.Length != 43 || pairToken.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromBase64String(pairToken.Replace('-', '+').Replace('_', '/') + "=");
            return bytes.Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static async Task PumpAsync(WebSocket source, WebSocket destination, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (!cancellationToken.IsCancellationRequested &&
               source.State is WebSocketState.Open or WebSocketState.CloseReceived &&
               destination.State == WebSocketState.Open)
        {
            var result = await source.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            if (result.MessageType is not (WebSocketMessageType.Binary or WebSocketMessageType.Text))
            {
                throw new WebSocketException("Unsupported WebSocket message type.");
            }

            await destination.SendAsync(
                buffer.AsMemory(0, result.Count),
                result.MessageType,
                result.EndOfMessage,
                cancellationToken);
        }
    }

    private sealed class RelayPairSession
    {
        private readonly object _gate = new();
        private WebSocket? _host;
        private WebSocket? _client;

        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool TryAdd(RelayPeerRole role, WebSocket socket)
        {
            lock (_gate)
            {
                if (role == RelayPeerRole.Host)
                {
                    if (_host is not null)
                    {
                        return false;
                    }

                    _host = socket;
                }
                else
                {
                    if (_client is not null)
                    {
                        return false;
                    }

                    _client = socket;
                }

                if (_host is not null && _client is not null)
                {
                    Ready.TrySetResult();
                }

                return true;
            }
        }

        public WebSocket GetPeer(RelayPeerRole role)
        {
            lock (_gate)
            {
                return role == RelayPeerRole.Host
                    ? _client ?? throw new InvalidOperationException("Client connection is missing.")
                    : _host ?? throw new InvalidOperationException("Host connection is missing.");
            }
        }

        public async Task CloseAsync()
        {
            WebSocket? host;
            WebSocket? client;
            lock (_gate)
            {
                host = _host;
                client = _client;
                _host = null;
                _client = null;
            }

            await TryCloseAsync(host);
            await TryCloseAsync(client);
        }

        private static async Task TryCloseAsync(WebSocket? socket)
        {
            if (socket is null || socket.State is WebSocketState.Closed or WebSocketState.Aborted)
            {
                return;
            }

            try
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Peer disconnected", CancellationToken.None);
            }
            catch (WebSocketException)
            {
                socket.Abort();
            }
            catch (ObjectDisposedException)
            {
                // The owning HTTP request has already closed its socket.
            }
        }
    }
}
