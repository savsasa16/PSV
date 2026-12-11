param([Parameter(Mandatory=$true)][ValidateSet('Host','Client')][string]$Role)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
try {
    $source = $PSScriptRoot
    $destination = Join-Path $env:LOCALAPPDATA "Programs\PsvRemotePrint\$Role"
    if (Get-Process -Name "PsvPrint.$Role" -ErrorAction SilentlyContinue) {
        throw "PSV $Role is running. Choose Exit from its tray menu, then open Setup again."
    }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    if ([IO.Path]::GetFullPath($source).TrimEnd('\') -ne [IO.Path]::GetFullPath($destination).TrimEnd('\')) {
        Get-ChildItem -LiteralPath $source | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
        }
    }
    $shell = New-Object -ComObject WScript.Shell
    $programs = [Environment]::GetFolderPath('Programs')
    $shortcut = $shell.CreateShortcut((Join-Path $programs "PSV Remote Print $Role.lnk"))
    $shortcut.TargetPath = Join-Path $destination "PsvPrint.$Role.exe"
    $shortcut.WorkingDirectory = $destination
    $shortcut.Save()
    Start-Process -FilePath $shortcut.TargetPath -ArgumentList '--setup' -WorkingDirectory $destination -WindowStyle Hidden
}
catch {
    [System.Windows.MessageBox]::Show($_.Exception.Message, 'PSV Setup') | Out-Null
    exit 1
}
