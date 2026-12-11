# Contributing to PSV

PSV aims to make printing between Windows computers easier without depending on Windows shared-printer connections. Contributions that improve reliability, installation, compatibility, and clear diagnostics are welcome.

## Report a problem

Search existing [issues](https://github.com/savsasa16/PSV/issues) first. Include:

- Windows version and build on both computers.
- PSV version or commit, and whether you used Setup or ran from source.
- Printer model, driver name/version, and whether it prints locally on the Host.
- Whether the problem affects discovery, approval, queue setup, direct XPS submission, or Relay.
- Steps to reproduce, expected behavior, and the exact error message.
- Relevant logs with document contents, tokens, keys, and personal information removed.

Use a harmless sample document when reproducing print issues. Follow [SECURITY.md](SECURITY.md) for suspected vulnerabilities.

## Development

Use Windows and the .NET 10 SDK. From the repository root:

```powershell
dotnet build PsvRemotePrint.slnx -c Release
dotnet run --project tests/PsvPrint.ApprovalChecks -c Release
dotnet run --project tests/PsvPrint.LanguageChecks -c Release
```

Approval checks require TCP port `38659` to be free. Language checks briefly create test windows. These checks use isolated Host state or avoid saving language preferences; neither confirms physical printer compatibility.

The main solution does not include Setup. Build installers using `scripts/Build-Setup.ps1` when changing installation behavior. The localization helper under `tools/LocalizationTool` rewrites source files or the string catalog when run; inspect its code and work on a branch before using it.

## Pull requests

1. Fork the repository and create a focused branch.
2. Explain the problem, the changed behavior, and how you verified it.
3. Add meaningful checks for behavior changes and update affected documentation.
4. For print-path changes, describe the actual Windows versions, applications, printer, and driver tested. Distinguish real printing from transport-only checks.
5. Keep generated installers, build output, credentials, and private documents out of commits.

Keep Thai and English UI entries consistent, including formatting placeholders. Preserve compatibility deliberately when changing protocol messages, credentials, or saved state.

Contributions are submitted under the project's [MIT License](LICENSE).
