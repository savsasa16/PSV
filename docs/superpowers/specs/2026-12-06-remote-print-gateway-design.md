# PSV Remote Print Gateway — Design

Date: 2026-12-06

## Current implementation status

This document describes the intended system-wide print workflow. The current prototype has Host and Client WPF apps, LAN discovery and pairing, protected local keys, encrypted XPS transport, a Host print adapter, and a WebSocket Relay. The Client installs an experimental XPS Document Writer queue and also allows manual `.xps` selection. Initial pairing currently happens on the LAN. The native Windows 10/11 virtual-printer package, installer/signing, persistent job recovery, and real-printer validation remain open work.

## Intent

Let Windows clients print ordinary documents from any Windows application to a physical printer managed by a Windows host. The host owns the physical printer's vendor driver. Each client installs one generic PSV print queue locally; it never downloads the physical printer's model-specific driver from the host.

## User flow

1. The host app selects an existing local Windows printer queue and advertises itself on the LAN.
2. A client agent finds the host automatically on the same LAN, or pairs once with a short-lived code for remote use.
3. Both agents connect outbound to the configured PSV rendezvous/relay endpoint when remote. The relay is self-hosted; this repository supplies the service and deployment instructions.
4. The user selects the stable `PSV Remote Print` queue in any Windows application.
5. The generic client queue is configured to produce legacy XPS (`.xps`). The client agent sends the job to the host, which submits it to the selected local Windows queue and reports job status.

## Goals

- Support Windows 10 22H2 and Windows 11 hosts and clients.
- Provide one generic local queue that works from standard Windows print dialogs.
- Discover hosts automatically on the local subnet.
- Print remotely without a third-party VPN, manual port forwarding, or an inbound host Internet port.
- Keep physical printer drivers and printer selection on the host.
- Support ordinary documents, A4/Letter, orientation, copies, and basic duplex when the host printer supports it.
- Authenticate paired clients, encrypt job content end-to-end, queue temporary failures, and report job status.

## Non-goals

- A full VPN, virtual network adapter, or access to any other LAN service.
- Receipt, label, plotter, stapling, or model-specific UI in the first release.
- Direct peer-to-peer NAT traversal in the first release; remote jobs use the relay path.
- Hosting the relay as a managed public service; deployment is the operator's responsibility.

## Architecture

- **Client app:** .NET 10 Windows desktop/tray agent plus a generic local printer queue. The elevated setup enables Microsoft XPS Document Writer and configures legacy XPS output; its default output format changes system-wide and is restored on queue removal. The queue sends XPS jobs to the agent over a local named pipe. On Windows 11 24H2+, the newer Windows Print Support Virtual Printer API may replace the legacy package in a later release; the first release needs a single Windows 10/11-compatible queue.
- **Host app:** .NET 10 Windows desktop/tray agent selects an installed printer queue, receives authorized legacy XPS jobs, submits them through Windows printing APIs, and retains job status.
- **LAN path:** mDNS/DNS-SD discovery followed by direct authenticated TLS job transfer.
- **Remote path:** host and client make outbound TLS WebSocket connections to the configured ASP.NET Core relay. The relay routes encrypted job chunks between paired devices and does not route arbitrary IP traffic.
- **Job pipeline:** client printer queue emits legacy XPS; host submits XPS to the selected local Windows print queue, where the installed printer driver performs final device rendering.
- **Driver distribution:** the physical printer's vendor package remains host-only. The client receives one generic PSV queue package locally rather than a shared printer connection. Production installation requires a properly signed driver package.

## Security and reliability

- Pairing code is single-use and expires after ten minutes.
- Per-install device keys are protected with Windows DPAPI; job streams use authenticated end-to-end encryption between client and host.
- LAN discovery advertises endpoint identity only. Job transfer requires an authorized device key.
- The relay sees routing metadata and ciphertext, but not document content.
- Jobs are stored in an encrypted temporary spool directory and deleted after completion or 24 hours.
- The client sees its own job status; the host can view and retry all jobs for that host.

## Implementation calls

- C#/.NET 10 WPF desktop/tray apps and ASP.NET Core relay service.
- A small native Windows printer package provides the Windows 10/11 generic queue; no kernel-mode driver is needed.
- mDNS/DNS-SD handles local discovery; TLS WebSockets handle remote control and relay traffic.
- A self-hosted public relay endpoint is required before remote use. LAN printing remains available without it.
- End-to-end encryption keeps print contents private from the relay.
