using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using PsvPrint.Host;
using PsvPrint.Host.Pairing;
using PsvPrint.Protocol;
using PsvPrint.Client;
using PsvPrint.Client.Discovery;

static void Check(bool value, string label) { if (!value) throw new Exception(label); Console.WriteLine("PASS: " + label); }
static async Task WaitFor(Func<bool> predicate) { using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5)); while (!predicate()) await Task.Delay(20, limit.Token); }
var root = Path.Combine(Path.GetTempPath(), "PSV-ApprovalChecks-" + Guid.NewGuid().ToString("N"));
var store = new HostStateStore(root);
var host = new HostController(store);
await using var server = new HostHttpServer(host);
await server.StartAsync();
var endpoint = new HostEndpoint(host.HostId, "Test", IPAddress.Loopback, ProtocolConstants.HostPort, host.CertificateThumbprint, DateTimeOffset.UtcNow);
var client = new PairingClient();
using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
using var agreement = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
var identity = DeviceIdentity.Create("test-client", signing.ExportSubjectPublicKeyInfo(), agreement.ExportSubjectPublicKeyInfo());
var info = await client.GetHostInformationAsync(endpoint);
Check(info.HostId == host.HostId, "Host TLS identity validated");
using var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate?.GetCertHashString(HashAlgorithmName.SHA256) == host.CertificateThumbprint });
var legacy = await http.PostAsync($"https://127.0.0.1:{ProtocolConstants.HostPort}/api/pair", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
Check(legacy.StatusCode == HttpStatusCode.NotFound, "Legacy code-pair endpoint disabled");
var request = client.RequestConnectionAsync(endpoint, "TEST-PC", identity);
await WaitFor(() => host.Approvals.GetPending().Count == 1);
Check(!request.IsCompleted && host.Clients.Count == 0, "Pending request grants no credentials");
using(var upgrade = new HttpRequestMessage(HttpMethod.Get, $"https://127.0.0.1:{ProtocolConstants.HostPort}/api/print")) {
upgrade.Headers.Add("Connection", "Upgrade"); upgrade.Headers.Add("Upgrade", "websocket"); upgrade.Headers.Add("Sec-WebSocket-Version", "13"); upgrade.Headers.Add("Sec-WebSocket-Key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
using var denied = await http.SendAsync(upgrade); Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Print denied before approval"); }
var id = host.Approvals.GetPending().Single().Id;
Check(host.ResolveConnection(id, true), "Host approves request");
var response = await request;
Check(response.Success && response.PairToken is not null && host.TryGetClientByToken(response.PairToken, out _), "Approved response issues working token");
Check(!host.ResolveConnection(id, true), "Approval cannot be replayed");
Check(new HostController(store).TryGetClientByToken(response.PairToken!, out _), "Approval survives Host reload");
using(var socket = new ClientWebSocket()) { socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate?.GetCertHashString(HashAlgorithmName.SHA256) == host.CertificateThumbprint; socket.Options.SetRequestHeader("Authorization", "Bearer " + response.PairToken); await socket.ConnectAsync(new Uri($"wss://127.0.0.1:{ProtocolConstants.HostPort}/api/print"), CancellationToken.None); Check(socket.State == WebSocketState.Open, "Approved Client opens print connection"); socket.Abort(); }
var rejected = client.RequestConnectionAsync(endpoint, "REJECT-PC", identity);
await WaitFor(() => host.Approvals.GetPending().Count == 1);
host.ResolveConnection(host.Approvals.GetPending().Single().Id, false);
try { await rejected; throw new Exception("Rejection unexpectedly succeeded"); } catch(InvalidOperationException) { Console.WriteLine("PASS: Rejection reaches Client"); }
Check(host.TryGetClientByToken(response.PairToken!, out _), "Rejecting re-pair preserves existing authorization");
using(var cancel = new CancellationTokenSource()) {
var cancelled = client.RequestConnectionAsync(endpoint, "CANCEL-PC", identity, cancel.Token);
await WaitFor(() => host.Approvals.GetPending().Count == 1); var cancelId = host.Approvals.GetPending().Single().Id; cancel.Cancel();
try { await cancelled; throw new Exception("Cancellation unexpectedly succeeded"); } catch(OperationCanceledException) { }
await WaitFor(() => host.Approvals.GetPending().Count == 0);
Check(!host.ResolveConnection(cancelId, true), "Cancelled request cannot be approved"); }
var broker = new ApprovalRequests(); using(var expiry = new CancellationTokenSource(TimeSpan.FromMilliseconds(50))) {
try { await broker.WaitAsync(new ConnectionRequest(identity, "TIMEOUT"), IPAddress.Loopback, expiry.Token); throw new Exception("Timeout did not cancel"); } catch(OperationCanceledException) { }
Check(broker.GetPending().Count == 0, "Timeout removes pending request"); }
var retry = client.RequestConnectionAsync(endpoint, "REAPPROVE-PC", identity);
await WaitFor(() => host.Approvals.GetPending().Count == 1); host.ResolveConnection(host.Approvals.GetPending().Single().Id, true);
var renewed = await retry;
Check(renewed.PairToken != response.PairToken && !host.TryGetClientByToken(response.PairToken!, out _), "Approved re-pair rotates old token");
Check(host.RevokeClient(identity.DeviceId) && !host.TryGetClientByToken(renewed.PairToken!, out _), "Revoke removes authorization");
Console.WriteLine("All approval checks passed; no documents were printed and production state was untouched.");

