# Third-party notices

PSV's original code is licensed under the [MIT License](LICENSE). Third-party components retain their own copyrights and license terms.

## Haukcode.Mdns 1.1.24

- Author: Hakan Lindestaf
- License: MIT
- [Source](https://github.com/HakanL/Haukcode.Mdns)
- [NuGet package](https://www.nuget.org/packages/Haukcode.Mdns/1.1.24)
- The upstream license is reproduced in [licenses/Haukcode.Mdns.LICENSE](licenses/Haukcode.Mdns.LICENSE).

This package supplies mDNS discovery and advertising for the Client and Host. Its package metadata declares no external dependencies for its target framework.

## Microsoft components

The apps use .NET, ASP.NET Core, WPF, and Windows Forms. The development-only localization helper references Roslyn assemblies supplied with the installed .NET SDK. These projects have their own licenses and notices:

- [.NET runtime](https://github.com/dotnet/runtime)
- [ASP.NET Core](https://github.com/dotnet/aspnetcore)
- [WPF](https://github.com/dotnet/wpf)
- [Windows Forms](https://github.com/dotnet/winforms)
- [Roslyn](https://github.com/dotnet/roslyn)

Preserve the license and third-party notice files included with runtime distributions when packaging self-contained applications. This document does not replace those distribution-specific notices.

The `licenses/` directory includes license/notice files from the Windows x64 .NET and ASP.NET Core runtime packages version 10.0.12, the Windows Desktop runtime license, and additional WPF/Windows Forms notices from their v10.0.0 source tags. Refresh these files when updating the packaged runtime. The installer build script copies this directory, PSV's license, and this notice file into each application payload.

Microsoft XPS Document Writer, Windows Print Spooler, Windows XPS Object Model, and printer vendor drivers are separately supplied Windows or vendor components. PSV's MIT license does not relicense them.
