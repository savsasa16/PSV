using System.Net;
using PsvPrint.Protocol;

namespace PsvPrint.Host.Pairing;

public sealed record PendingConnection(Guid Id, ConnectionRequest Request, IPAddress Address, DateTimeOffset ExpiresAt)
{
    public string DisplayName => $"{Request.DeviceName}  ·  {Address}  ·  {Request.Client.DeviceId[..Math.Min(8, Request.Client.DeviceId.Length)]}";
}

public sealed class ApprovalRequests
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, (PendingConnection View, TaskCompletionSource<PairingResponse> Completion, CancellationToken Cancellation)> pending = new();
    public event Action? Changed;
    public IReadOnlyList<PendingConnection> GetPending()
    {
        lock (gate) return pending.Values.Select(item => item.View).ToArray();
    }

    public async Task<PairingResponse> WaitAsync(ConnectionRequest request, IPAddress address, CancellationToken cancellationToken)
    {
        var view = new PendingConnection(Guid.NewGuid(), request, address, DateTimeOffset.UtcNow.AddMinutes(2));
        var completion = new TaskCompletionSource<PairingResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pending.Count >= 32) throw new InvalidOperationException("Host has too many pending requests. Retry later.");
            if (pending.Values.Any(item => item.View.Request.Client.DeviceId == request.Client.DeviceId))
                throw new InvalidOperationException("A request from this Client is already waiting for approval.");
            pending.Add(view.Id, (view, completion, cancellationToken));
        }
        Changed?.Invoke();
        try { return await completion.Task.WaitAsync(cancellationToken); }
        finally
        {
            lock (gate) pending.Remove(view.Id);
            Changed?.Invoke();
        }
    }

    public bool Resolve(Guid id, Func<PendingConnection, PairingResponse> resolve)
    {
        lock (gate)
        {
            if (!pending.TryGetValue(id, out var item) || item.View.ExpiresAt <= DateTimeOffset.UtcNow || item.Cancellation.IsCancellationRequested) return false;
            // Persist approval before releasing credentials to the waiting HTTP request.
            var response = resolve(item.View);
            pending.Remove(id);
            item.Completion.TrySetResult(response);
        }
        Changed?.Invoke();
        return true;
    }
}
