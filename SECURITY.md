# Security policy

PSV is an experimental remote printing project. There is no supported stable release series or guaranteed security response timeline yet. Security work targets the current `main` branch.

## Report a vulnerability

Use GitHub's [private vulnerability reporting](https://github.com/savsasa16/PSV/security/advisories/new) for authentication bypasses, cryptographic issues, document disclosure, or other security-sensitive findings. Do not publish secrets or exploit details in a public issue.

Include the affected commit, component, reproduction steps, impact, and a minimal harmless example. Never attach real pair tokens, private keys, certificates containing private keys, or confidential print documents.

## Deployment boundaries

- Initial LAN discovery is not independently authenticated. Compare Host fingerprints through a trusted channel when establishing trust.
- Approve only intended Clients. Device names in connection requests are supplied by the requesting Client.
- Restrict Host access to trusted networks and use a trusted TLS certificate for a public Relay.
- Document contents are encrypted end to end, but Relay can observe routing tokens and application metadata.
- Local plaintext spool files exist during processing and cleanup is best effort.
- The shared pair token is not a separate credential for each Relay role.

See [README.md](README.md) for known limitations, including the current Host/Relay token-format incompatibility. These notes describe the current implementation, not a security certification.
