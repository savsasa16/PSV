# PSV Remote Print

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows-0078D4)](#requirements)
[![Status: Prototype](https://img.shields.io/badge/Status-Prototype-orange)](#current-limitations)

**A Windows remote printing project built to take the frustration out of Windows printer sharing.**

PSV was created in response to recurring problems with sharing printers on Windows 11: printer or computer name errors, access denied messages, and connection failures with codes in the `0x000007…` range. The goal is simple: install the apps, request access to a Host, get approval, and print.

PSV provides its own application-level connection between computers. The Host keeps the physical printer's driver and submits received documents to its local Windows print queue. Clients send documents through PSV instead of connecting to a Windows shared printer over SMB/RPC.

Windows still handles document generation and local printing. PSV aims to avoid the shared-printer connection and permission workflow; it does not repair every Windows printing error or replace the local Print Spooler.

> **Status: prototype.** The Windows application-to-queue-to-named-pipe path still needs end-to-end validation across Windows 10/11 and real printers. Relay has a known token compatibility issue described below. Treat this project as experimental rather than production-ready.

## How it works

```mermaid
flowchart LR
    App[Windows application] --> Queue[PSV printer queue]
    Queue --> XPS[Microsoft XPS Document Writer]
    XPS --> Pipe[Local named pipe]
    Pipe --> Client[PSV Client]
    File[Manually selected XPS file] --> Client
    Client -->|Encrypted document over LAN WSS| Host[PSV Host]
    Client -->|Internet WSS| Relay[Self-hosted Relay]
    Relay -->|Outbound Host connection| Host
    Host --> Verify[Decrypt and verify]
    Verify --> Spool[Windows print queue and driver]
    Spool --> Printer[Physical printer]
```

- **Host:** runs on the computer that can already print to the physical printer. Select an installed Windows printer and approve Clients that may use it.
- **Client:** discovers Hosts on the LAN, requests approval, and sends XPS documents. An experimental Windows printer queue exposes PSV to applications such as Word, Excel, and browsers.
- **Relay:** an optional, self-hosted WebSocket service for communication across networks. Both computers connect outward, so the Host does not need Internet-facing port forwarding. See the Relay blocker below before deploying it.

The Client does not need the physical printer's vendor driver. Its queue uses Microsoft XPS Document Writer v4 to generate a document that the Host prints through its own driver.

## Features

- Automatic LAN discovery using mDNS.
- Host-approved pairing with requests that expire after two minutes and can be canceled by the Client.
- Host-side Client revocation and Client-side removal of saved Hosts.
- Direct LAN printing over HTTPS/WebSocket with certificate fingerprint pinning.
- End-to-end encryption of document contents and signed print jobs.
- XPS submission to Windows print queues, including OpenXPS conversion on the Host.
- An experimental Client queue named `PSV - <Host name>`.
- Tray operation, setup wizard, and optional startup after Windows sign-in.
- Thai and English desktop UI with a saved language preference.
- Separate Windows x64 Host and Client installers with the .NET runtime included.

## Requirements

- Windows with the required desktop and printing components. Windows 10/11 interoperability remains a validation target, not a guarantee that every configuration is supported.
- A printer installed and working locally on the Host.
- Host and Client on the same LAN for initial discovery and approval.
- Administrator approval on the Client when enabling XPS Document Writer or creating its printer queue.
- Both apps running while printing. They are desktop apps, not Windows Services.

Current installer builds target Windows x64. Self-contained installers do not require users to install the .NET SDK separately. Building from source requires the .NET 10 SDK on Windows.

## Install and print on a LAN

### Download installers

Download the **Windows x64 installers** from [GitHub Releases](https://github.com/savsasa16/PSV/releases):

- [PSV Host Setup](https://github.com/savsasa16/PSV/releases/download/v0.1.0-preview.1/PSV-Host-Setup.exe) — install on the computer connected to the physical printer.
- [PSV Client Setup](https://github.com/savsasa16/PSV/releases/download/v0.1.0-preview.1/PSV-Client-Setup.exe) — install on computers that send print jobs.

The first release is **v0.1.0-preview.1**, an experimental prerelease. Installers include the .NET runtime and are unsigned; Windows may display a publisher or SmartScreen warning. Read the release notes and current limitations before testing. GitHub's automatic source archives are not the installers.

The installer build script produces:

```text
artifacts/PSV-Host-Setup.exe
artifacts/PSV-Client-Setup.exe
```

The `artifacts/` directory is ignored by Git. Download installers from Releases or generate them using the build instructions below; a normal source clone does not include them.

### 1. Set up the Host

1. Confirm that the printer can print directly from the Host computer.
2. Exit any running PSV Host instance through its tray menu before updating.
3. Run `PSV-Host-Setup.exe`, choose an installation folder, and choose whether to start PSV after Windows sign-in.
4. Select the physical printer in the embedded settings screen and wait for the Host to become online.
5. Allow PSV through Windows Firewall on the trusted private network. Discovery uses UDP `5353`; the Host listens on TCP `38659`.
6. Finish Setup and leave the Host running in the tray.

### 2. Connect a Client

1. Run `PSV-Client-Setup.exe` on another computer on the same LAN.
2. Select the discovered Host and request a connection.
3. On the Host, review the pending request and approve the intended device. Its displayed name is supplied by the Client; check the address and device details as well.
4. The Client receives the result automatically. Requests expire after two minutes.
5. Select the approved Host and run printer queue setup. Accept the Windows UAC prompt.
6. Finish Setup. The Windows printer list should contain `PSV - <Host name>`.

The current flow uses Host approval rather than the older six-digit pairing code. Update both sides if an older installation cannot use connection requests. Host certificate fingerprints are available in the UI for comparison.

### 3. Print

Keep both apps running, open a Windows application's Print dialog, and select the PSV queue. The queue is bound to the Host chosen during queue setup.

To check transport separately from Windows queue capture, select an `.xps` file in the Client and send it directly over the LAN.

Closing or minimizing an app hides it in the tray. Double-click its tray icon to reopen it, or use the tray menu to exit completely.

### Queue setup and removal

The Client queue uses Microsoft XPS Document Writer v4 and a Windows Local Port pointing to:

```text
\\.\pipe\PsvRemotePrintV1
```

Current setup can enable the XPS Document Writer Windows feature. It does not force a Print Spooler restart or change the machine-wide XPS output-format policy. Windows may request a reboot after enabling the feature. Renaming an existing PSV queue requires its pending jobs to finish first.

To remove PSV queues, run this from the repository root in an elevated PowerShell window:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Remove-PSVPrintQueue.ps1
```

This removes queues using the PSV pipe and XPS driver. It can also restore an output-format policy backup left by an older PSV setup.

## Connections and protocol

| Connection | Endpoint / transport | Purpose |
| --- | --- | --- |
| LAN discovery | mDNS, UDP `5353`, service `_psvprint._tcp` | Advertise and discover Hosts |
| Host information | `GET https://<host>:38659/api/info` | Read Host identity and public key |
| Connection request | `POST https://<host>:38659/api/pair/request` | Wait for Host approval |
| Direct printing | `wss://<host>:38659/api/print` | Send jobs using the saved pair token |
| Relay | `wss://<relay>/relay?role=host` or `role=client` | Join the peers by pair token |
| Relay health | `GET /healthz` | Basic service health endpoint |
| Local queue capture | Named pipe `PsvRemotePrintV1` | Receive print data inside the Client computer |

A job consists of a JSON header, an encrypted binary payload, and a JSON status response. Documents are limited to **100 MiB**. The header carries the job ID, Host and Client IDs, content type, length, SHA-256 checksum, and optional print settings.

For Windows queue jobs, the Client chooses direct transport when it discovers the paired Host on the LAN; otherwise, it chooses Relay. It does not automatically retry a failed direct send through Relay.

## Security model

- **Transport:** HTTPS/WSS protects network connections. Direct Host connections pin the saved SHA-256 certificate fingerprint. Relay connections use normal TLS certificate validation.
- **Document encryption:** each job uses an ephemeral ECDH P-256 key, SHA-256-based key derivation, and AES-GCM encryption in 64 KiB chunks.
- **Authenticity and integrity:** ECDSA signatures, authenticated chunks, document length, and SHA-256 checks are verified before submission to Windows printing.
- **Local credentials:** keys, pair tokens, and configuration are stored using Windows DPAPI under the current Windows user.
- **Authorization:** the Host approves and can revoke Clients. Pair tokens are bearer credentials and must be kept private.

The Relay forwards encrypted document contents without the Host's decryption key. It can still observe routing tokens, connection metadata, and application-level JSON headers and statuses, including document size and hash. End-to-end encryption covers document contents, not all metadata.

Initial discovery advertises the Host fingerprint over mDNS. Pinning checks consistency with that discovered identity; it does not independently authenticate the first discovery. Compare fingerprints through a trusted channel when establishing trust.

Temporary plaintext spool files exist on endpoint computers during processing and are deleted on a best-effort basis. DPAPI protects saved configuration, not every temporary document file.

## Optional Relay deployment

> **Known blocker for newly approved pairs:** Host approval currently issues a 64-character hexadecimal token, while Relay accepts only 43-character Base64URL tokens representing 32 bytes. Relay rejects the new tokens with HTTP `401`. The instructions below describe the intended infrastructure; token formats must be aligned before using Relay with newly approved pairs.

Relay is a live forwarding service. Both peers must be online; it does not store jobs for later delivery and is not a VPN.

Build its Docker image from the repository root:

```powershell
docker build -f src/PsvPrint.Relay/Dockerfile -t psv-print-relay .
```

The image listens on HTTPS port `8443`. Provide a PFX certificate for the Relay hostname and configure its password through your deployment environment or secret store. After setting `PSV_RELAY_CERT_PASSWORD` in the PowerShell environment, for example:

```powershell
docker run -d --name psv-print-relay --restart unless-stopped `
  -p 443:8443 `
  -v "C:/secure/relay.pfx:/https/relay.pfx:ro" `
  -e ASPNETCORE_Kestrel__Certificates__Default__Path=/https/relay.pfx `
  -e "ASPNETCORE_Kestrel__Certificates__Default__Password=$env:PSV_RELAY_CERT_PASSWORD" `
  psv-print-relay
```

The certificate must be trusted by both Windows computers. Configure the same `https://` Relay URL on the Host and in the Client's saved Host settings. Initial pairing still happens on the LAN. This example terminates TLS in Kestrel inside the container.

## Build from source

On Windows with the .NET 10 SDK installed:

```powershell
dotnet build PsvRemotePrint.slnx
```

Start the desktop apps:

```powershell
dotnet run --project src/PsvPrint.Host/PsvPrint.Host.csproj
dotnet run --project src/PsvPrint.Client/PsvPrint.Client.csproj
```

Build self-contained Windows x64 installers:

```powershell
.\scripts\Build-Setup.ps1
```

To build only one role:

```powershell
.\scripts\Build-Setup.ps1 -Role Host
.\scripts\Build-Setup.ps1 -Role Client
```

The script publishes each app, packages its payload, and builds a single-file Setup executable. Setup is built separately from the main solution. The Host includes the native XPS converter executable; its C++ source is in `src/PsvPrint.XpsConvert/main.cpp`.

### Approval checks

Run the approval check program on Windows with Host port `38659` available:

```powershell
dotnet run --project tests/PsvPrint.ApprovalChecks -c Release
```

These checks use an isolated temporary Host state directory. They do not establish real-printer compatibility or validate the complete Windows application printing path.

Check the Thai/English UI catalog and language switching:

```powershell
dotnet run --project tests/PsvPrint.LanguageChecks -c Release
```

Language checks briefly open test windows and do not save changes to the user's language preference.

## Technology and source layout

| Path | Responsibility |
| --- | --- |
| `src/PsvPrint.Client` | WPF Client, discovery, pairing, sending, and named-pipe receiver |
| `src/PsvPrint.Host` | WPF Host, embedded ASP.NET Core/Kestrel server, authorization, and Windows printing |
| `src/PsvPrint.Protocol` | Shared messages, validation, WebSocket framing, encryption, and DPAPI wrapper |
| `src/PsvPrint.Relay` | ASP.NET Core WebSocket forwarding service and Dockerfile |
| `src/PsvPrint.Setup` | WPF installer with embedded application payload |
| `src/PsvPrint.XpsConvert` | C++ converter using Windows XPS Object Model / COM |
| `src/Desktop` | Shared tray, startup, wizard, and desktop theme code |
| `scripts` | Installer builds and Windows queue setup/removal |
| `tests/PsvPrint.ApprovalChecks` | Approval flow checks |
| `tests/PsvPrint.LanguageChecks` | Translation and UI language-switching checks |
| `tools/LocalizationTool` | Development helper for collecting and rewriting localized strings |

The desktop apps use C#/.NET 10, WPF, Windows Forms tray integration, `System.Printing`, and Haukcode.Mdns. Configuration is stored as DPAPI-protected files rather than in a database. Relay sessions are held in process memory.

## Current limitations

- The Local Port / named-pipe queue integration is experimental and still needs real Windows 10/11 and printer testing.
- Newly approved pairs cannot use Relay until the token format mismatch above is resolved.
- Jobs, Relay sessions, and duplicate-job tracking do not have durable recovery across restarts.
- Duplicate detection uses a bounded in-memory Job ID cache. Manually sending a file again creates a new Job ID and may print it again.
- A `Queued` result means Windows accepted the job into its print queue. It does not confirm that paper was printed successfully.
- The Client can save multiple Hosts, but the Windows queue is bound to one Host at a time through a shared pipe.
- The saved direct address can become stale if the Host's IP changes. Automatic transport selection is based on discovery, not a successful connectivity probe.
- Optional paper size, orientation, copies, and duplex fields exist in the protocol, but the Client currently sends no explicit settings object and the Host does not map those fields to a PrintTicket.
- A pair shares its Relay bearer token between roles. A token holder can occupy that pair's Relay slot; separate role credentials are not implemented.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| Host is not discovered | Keep both apps running on the same trusted LAN; check mDNS filtering, guest Wi-Fi isolation, and firewall rules. |
| Connection request fails | Update both sides to the Host-approval version and check the Host's pending requests. |
| Queue setup requests a reboot | Restart Windows after enabling XPS Document Writer, then run queue setup again. |
| Windows queue produces no job | Check Client status, queue destination, XPS Document Writer, and the experimental pipe path. Try direct XPS submission to isolate transport from capture. |
| Host reports printer failure | Verify that the selected printer works locally and is not offline or in an error state. |
| Relay returns `401` | Check the known pair-token format mismatch before investigating deployment settings. |
| Installer cannot replace files | Exit PSV through its tray menu before updating; choose a writable installation folder. |

Queue setup logs are under `%PROGRAMDATA%\PsvRemotePrint`. Default application state and temporary spool directories are under `%LOCALAPPDATA%\PsvRemotePrint`. Setup error logs are under `%TEMP%\PsvRemotePrint-Setup` when logging succeeds.

Additional [installation notes](docs/INSTALL.md), the original [design](docs/superpowers/specs/2026-12-06-remote-print-gateway-design.md), and the original [implementation plan](docs/superpowers/plans/2026-12-06-remote-print-gateway.md) are available in Thai. Some describe earlier iterations; use this README for the current approval workflow and queue behavior.

## Contributing and support

Report reproducible problems or suggest improvements through [GitHub Issues](https://github.com/savsasa16/PSV/issues). Include Windows versions, the affected component, and sanitized error details. See [CONTRIBUTING.md](CONTRIBUTING.md) for development and testing guidance.

Report security-sensitive issues privately as described in [SECURITY.md](SECURITY.md).

## License

PSV is released under the [MIT License](LICENSE), allowing use, modification, redistribution, and commercial use while preserving the copyright and license notice. The software is provided without warranty.

Third-party components remain subject to their own terms; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
