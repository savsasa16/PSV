#Requires -RunAsAdministrator

$ErrorActionPreference = 'Stop'
$queueName = 'PSV Remote Print'
$portName = '\\.\pipe\PsvRemotePrintV1'
$policyKeyPath = 'Software\Policies\Microsoft\Windows NT\Printers'
$policyValueName = 'MXDWUseLegacyOutputFormatMSXPS'
$policyBackupPath = Join-Path (Join-Path $env:ProgramData 'PsvRemotePrint') 'mxdw-output-format-backup.json'

foreach ($queue in @(Get-Printer | Where-Object { $_.PortName -eq $portName -and $_.DriverName -eq 'Microsoft XPS Document Writer v4' })) {
    Remove-Printer -Name $queue.Name
}

$port = Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue
if ($port -and $port.PortMonitor -eq 'Local Monitor') {
    Remove-PrinterPort -Name $portName
}

if (Test-Path -LiteralPath $policyBackupPath) {
    $backup = Get-Content -LiteralPath $policyBackupPath -Raw | ConvertFrom-Json
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($policyKeyPath, $true)
    if ($key) {
        try {
            $hasValue = $key.GetValueNames() -contains $policyValueName
            if ($hasValue -and $key.GetValueKind($policyValueName) -eq [Microsoft.Win32.RegistryValueKind]::DWord -and [int]$key.GetValue($policyValueName) -eq 1) {
                if ($backup.HadValue) {
                    $key.SetValue($policyValueName, [int]$backup.Value, [Microsoft.Win32.RegistryValueKind]::DWord)
                }
                else {
                    $key.DeleteValue($policyValueName, $false)
                }
                Write-Host 'Restored the previous Microsoft XPS Document Writer output-format setting.'
            }
            else {
                Write-Host 'The Microsoft XPS Document Writer policy changed after PSV setup; leaving the current value untouched.'
            }
        }
        finally {
            $key.Close()
            Remove-Item -LiteralPath $policyBackupPath -Force
        }
    }
    else {
        Remove-Item -LiteralPath $policyBackupPath -Force
    }
}

Write-Host "Removed the PSV local queue and named-pipe port."
