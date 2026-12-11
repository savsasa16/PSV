# PSV Remote Print Gateway Implementation Plan

> **For agentic workers:** Implement this plan task-by-task in the current session. The approved design is in `docs/superpowers/specs/2026-12-06-remote-print-gateway-design.md`.

**Goal:** Build a Windows 10/11 system-wide print queue that sends ordinary documents to a host printer over LAN or a self-hosted relay.

**Architecture:** A generic locally-installed client queue emits OXPS to a .NET client agent. The agent discovers the host over mDNS on LAN or transfers encrypted jobs through an outbound WebSocket relay. The Windows host agent submits OXPS to an installed local printer queue.

**Tech Stack:** C#/.NET 10 WPF; ASP.NET Core; Windows Driver Kit native user-mode print package; Windows printing APIs; mDNS/DNS-SD; TLS WebSockets; DPAPI.

**Spec:** `docs/superpowers/specs/2026-12-06-remote-print-gateway-design.md`

## Prototype progress (2026-12-06)

Implemented: shared protocol and crypto, DPAPI-protected Host/Client state, LAN discovery, pinned-TLS LAN pairing, Host printer selection/submission, manual OXPS file sending, and a self-hosted WebSocket relay path. The Host/Client UI exists, but the Client does not yet install or expose a system print queue. Pairing is LAN-only; job retry/status persistence and restart-safe replay protection are not implemented. Native print-package work and any physical-printer validation remain open. `dotnet build PsvRemotePrint.slnx` succeeds; no print job was run in this environment.

## Global Constraints

- Minimum host/client OS: Windows 10 22H2; Windows 11 supported.
- Physical printer vendor drivers run only on the host.
- Client queue is generic and installed locally; do not use Windows shared-printer Point-and-Print.
- Remote relay forwards authenticated encrypted PSV traffic only; it does not tunnel arbitrary IP traffic.
- Remote printing requires a deployed public relay endpoint; LAN printing must work without it.
- Do not include a kernel-mode driver.
- Do not claim print support for non-OXPS jobs or specialty printer features in the first release.

## Review Focus

- Invalid, expired, or reused pairing code must not authorize a device.
- Client disconnect or relay interruption during a job must leave a retryable host job without duplicating a completed print.
- Corrupt or oversized OXPS job must be rejected before spooling.
- Host printer offline must retain job status and allow retry without losing document data.
- LAN discovery must remain subnet-local and must not bypass device pairing.

---

### Task 1: Solution structure and shared contracts

**Files:**
- Create `PsvRemotePrint.slnx`
- Create `src/PsvPrint.Protocol/PsvPrint.Protocol.csproj`
- Create `src/PsvPrint.Protocol/PrintJobEnvelope.cs`
- Create `src/PsvPrint.Protocol/DeviceIdentity.cs`
- Create `src/PsvPrint.Host/PsvPrint.Host.csproj`
- Create `src/PsvPrint.Client/PsvPrint.Client.csproj`
- Create `src/PsvPrint.Relay/PsvPrint.Relay.csproj`

**Interfaces:**
- `PrintJobEnvelope`: job ID, host ID, client ID, payload length, SHA-256, media settings, and encrypted OXPS payload.
- `DeviceIdentity`: stable device ID plus DPAPI-protected ECDSA P-256 signing and ECDH P-256 key material.

- [ ] Scaffold three .NET 10 Windows projects and shared protocol library.
- [ ] Define JSON control messages and a versioned binary job envelope with a 100 MiB payload limit.
- [ ] Build the solution and confirm all three apps reference only the shared protocol library.

### Task 2: LAN discovery and pairing

**Files:**
- Create `src/PsvPrint.Protocol/PairingCode.cs`
- Create `src/PsvPrint.Host/Discovery/HostAdvertiser.cs`
- Create `src/PsvPrint.Client/Discovery/HostDiscovery.cs`
- Create `src/PsvPrint.Host/Pairing/PairingRegistry.cs`
- Create `src/PsvPrint.Client/Pairing/PairingClient.cs`

**Interfaces:**
- `PairingCode.Create(DateTimeOffset now) -> PairingCode`
- `PairingRegistry.TryPair(string code, DeviceIdentity client, DateTimeOffset now) -> PairingResult`
- `HostDiscovery.FindAsync(CancellationToken) -> IAsyncEnumerable<HostEndpoint>`

- [ ] Implement one-use 10-minute pairing codes and deny expired/reused codes.
- [ ] Advertise the host over mDNS/DNS-SD on LAN, with identity but no credentials.
- [ ] Let the client list discovered hosts and pair after host approval.
- [ ] Build the apps and manually inspect same-subnet discovery and expired-code behavior.

### Task 3: LAN job transport and host printing

**Files:**
- Create `src/PsvPrint.Protocol/JobCrypto.cs`
- Create `src/PsvPrint.Host/Jobs/HostJobReceiver.cs`
- Create `src/PsvPrint.Host/Printing/WindowsPrintQueue.cs`
- Create `src/PsvPrint.Client/Jobs/DirectHostTransport.cs`

**Interfaces:**
- `JobCrypto.Encrypt(Stream source, DeviceKey clientKey, DeviceKey hostKey) -> EncryptedJobStream`
- `HostJobReceiver.ReceiveAsync(Stream source, DeviceIdentity client) -> PrintJobStatus`
- `WindowsPrintQueue.SubmitAsync(string printerName, Stream oxps, PrintSettings settings) -> PrintJobStatus`

- [ ] Authenticate paired devices and encrypt job streams end-to-end.
- [ ] Receive OXPS on the host and submit it to the configured Windows printer queue.
- [ ] Return accepted/printing/completed/failed status with idempotent job IDs.
- [ ] Manually verify a small OXPS document prints once on an installed Windows queue.

### Task 4: Remote relay transport

**Files:**
- Create `src/PsvPrint.Relay/Program.cs`
- Create `src/PsvPrint.Relay/RelayHub.cs`
- Create `src/PsvPrint.Host/Jobs/RelayHostTransport.cs`
- Create `src/PsvPrint.Client/Jobs/RelayClientTransport.cs`

**Interfaces:**
- `RelayHub.ConnectAsync(WebSocket socket, DeviceIdentity identity, CancellationToken) -> Task`
- `RelayHub.ForwardAsync(string hostId, RelayFrame frame) -> RelayDeliveryStatus`
- Host and client transports share the same `PrintJobEnvelope` from Task 1.

- [ ] Implement outbound TLS WebSocket connections from host and client to relay.
- [ ] Match authenticated client/host sessions and stream encrypted job chunks without persisting plaintext.
- [ ] Add configurable relay URL and deployment instructions for a public HTTPS endpoint.
- [ ] Manually verify remote pairing, delivery, relay disconnect, and resume/retry behavior.

### Task 5: Generic client print queue

**Files:**
- Create `src/PsvPrint.Client/Printing/ClientPrintAgent.cs`
- Create `src/PsvPrint.Driver/` native print package and user-mode port monitor sources
- Create `installer/` signed package installation scripts

**Interfaces:**
- `ClientPrintAgent.SubmitAsync(Stream oxps, PrintSettings settings, CancellationToken) -> PrintJobStatus`
- Native queue/port sends each completed OXPS spool job to the agent over a per-user named pipe.

- [ ] Add the generic `PSV Remote Print` queue backed by a Windows 10/11-compatible XPS print pipeline.
- [ ] Deliver captured OXPS jobs to the client agent over a named pipe.
- [ ] Install the queue locally with elevated setup; never retrieve a driver from the host.
- [ ] Manually print from Notepad and a browser, then confirm the agent receives an OXPS job.

### Task 6: Host/client UI, queue status, and recovery

**Files:**
- Create `src/PsvPrint.Host/MainWindow.xaml` and `MainWindow.xaml.cs`
- Create `src/PsvPrint.Client/MainWindow.xaml` and `MainWindow.xaml.cs`
- Create `src/PsvPrint.Host/Jobs/JobStore.cs`
- Create `src/PsvPrint.Client/Jobs/ClientJobHistory.cs`

- [ ] Add host setup for selecting one installed printer queue and approving paired clients.
- [ ] Add client setup for pairing, auto-selecting LAN or relay path, and showing one queue.
- [ ] Persist encrypted pending jobs for up to 24 hours, expose retry, and remove completed payloads.
- [ ] Manually verify offline printer recovery, status updates, and duplicate-job prevention.

## Self-review

- Spec coverage: client queue, host printing, LAN discovery, remote relay, pairing, E2E job encryption, queue recovery, and non-goals each map to a task above.
- Main assumption: the generic user-mode print package can capture OXPS reliably on Windows 10 22H2 and Windows 11; verify this before the network/UI work is considered shippable.
- External deployment requirement: remote use does not work until an operator deploys the relay and configures its public URL.
- Production requirement: the generic client print package must be signed for normal installation.
