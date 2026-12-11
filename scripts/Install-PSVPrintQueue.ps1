#Requires -RunAsAdministrator
param([ValidatePattern('^[\p{L}\p{N}._-]{1,128}$')][string]$HostName)

$ErrorActionPreference = 'Stop'
$featureName = 'Printing-XPSServices-Features'
$queueName = 'PSV Remote Print'
if ($HostName) { $queueName = "PSV - $HostName" }
$portName = '\\.\pipe\PsvRemotePrintV1'
$driverName = 'Microsoft XPS Document Writer v4'
$policyKeyPath = 'Software\Policies\Microsoft\Windows NT\Printers'
$policyValueName = 'MXDWUseLegacyOutputFormatMSXPS'
$logDirectory = Join-Path $env:ProgramData 'PsvRemotePrint'
$logPath = Join-Path $logDirectory ("queue-setup-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date))
$policyBackupPath = Join-Path $logDirectory 'mxdw-output-format-backup.json'
$transcriptStarted = $false
$exitCode = 0
$script:policyChangedThisRun = $false
$script:policyBackupCreatedThisRun = $false
$script:queueConfigured = $false

function Set-PsvMxdwOutputFormat {
    $key = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey($policyKeyPath)
    if (-not $key) {
        throw "Could not open the Windows policy key for MXDW output format."
    }

    try {
        $hasValue = $key.GetValueNames() -contains $policyValueName
        if ($hasValue) {
            $kind = $key.GetValueKind($policyValueName)
            if ($kind -ne [Microsoft.Win32.RegistryValueKind]::DWord) {
                throw "Windows policy '$policyValueName' exists with an unexpected registry type '$kind'."
            }
            $currentValue = [int]$key.GetValue($policyValueName)
            if ($currentValue -eq 1) {
                Write-Output 'Microsoft XPS Document Writer is already configured for legacy XPS output.'
                return
            }
        }

        if (-not (Test-Path -LiteralPath $policyBackupPath)) {
            $previousValue = $null
            if ($hasValue) {
                $previousValue = [int]$currentValue
            }
            $backup = [ordered]@{
                HadValue = [bool]$hasValue
                Value = $previousValue
            }
            $backup | ConvertTo-Json -Compress | Set-Content -LiteralPath $policyBackupPath -Encoding UTF8 -NoNewline
            $script:policyBackupCreatedThisRun = $true
        }

        $key.SetValue($policyValueName, 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $script:policyChangedThisRun = $true
        Write-Output 'Configured Microsoft XPS Document Writer to output legacy XPS (.xps) for compatibility with the Host print queue.'
    }
    finally {
        $key.Close()
    }
}

function Restore-PsvMxdwOutputFormat {
    if (-not (Test-Path -LiteralPath $policyBackupPath)) {
        return
    }

    $backup = Get-Content -LiteralPath $policyBackupPath -Raw | ConvertFrom-Json
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($policyKeyPath, $true)
    if (-not $key) {
        Remove-Item -LiteralPath $policyBackupPath -Force
        return
    }

    try {
        $hasValue = $key.GetValueNames() -contains $policyValueName
        if ($hasValue -and $key.GetValueKind($policyValueName) -eq [Microsoft.Win32.RegistryValueKind]::DWord -and [int]$key.GetValue($policyValueName) -eq 1) {
            if ($backup.HadValue) {
                $key.SetValue($policyValueName, [int]$backup.Value, [Microsoft.Win32.RegistryValueKind]::DWord)
            }
            else {
                $key.DeleteValue($policyValueName, $false)
            }
            Write-Output 'Restored the previous Microsoft XPS Document Writer output-format setting.'
        }
        else {
            Write-Output 'The Microsoft XPS Document Writer policy changed after PSV setup; leaving the current value untouched.'
        }
    }
    finally {
        $key.Close()
        Remove-Item -LiteralPath $policyBackupPath -Force
    }
}

try {
    New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
    Start-Transcript -Path $logPath -Append | Out-Null
    $transcriptStarted = $true

    $feature = Get-WindowsOptionalFeature -Online -FeatureName $featureName
    if ($feature.State -ne 'Enabled') {
        Write-Output "Enabling Windows feature '$featureName'..."
        $featureResult = Enable-WindowsOptionalFeature -Online -FeatureName $featureName -All -NoRestart
        if ($featureResult.RestartNeeded) {
            Write-Output 'Windows needs to restart before the XPS print driver can be installed.'
            $exitCode = 3010
        }
    }

    if ($exitCode -eq 0) {
        $driver = Get-PrinterDriver -Name $driverName -ErrorAction SilentlyContinue
        if (-not $driver) {
            Write-Output "XPS feature is enabled but driver '$driverName' is not ready; a restart is required."
            $exitCode = 3010
        }
    }

    if ($exitCode -eq 0) {
        $spooler = Get-Service -Name Spooler
        if ($spooler.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Running) {
            Start-Service -Name Spooler -ErrorAction Stop
            (Get-Service -Name Spooler).WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(30))
        }
        $existingQueue = Get-Printer -Name $queueName -ErrorAction SilentlyContinue
        if ($existingQueue -and ($existingQueue.DriverName -ne $driverName -or $existingQueue.PortName -ne $portName)) {
            throw "A different printer queue named '$queueName' already exists. Remove or rename it before installing PSV."
        }

        # Host supports both MSXPS and OpenXPS; no machine-wide format policy is needed.

        $psvQueues = @(Get-Printer | Where-Object { $_.PortName -eq $portName -and $_.DriverName -eq $driverName })
        if ($psvQueues.Count -gt 1) { throw 'More than one PSV queue uses this pipe. Remove duplicate PSV queues before setup.' }
        if (-not $existingQueue -and $psvQueues.Count -eq 1) {
            if (@(Get-PrintJob -PrinterName $psvQueues[0].Name).Count -gt 0) {
                throw 'Wait for pending PSV jobs to finish before renaming the queue.'
            }
            Rename-Printer -Name $psvQueues[0].Name -NewName $queueName
            $existingQueue = Get-Printer -Name $queueName
            Write-Output "Renamed PSV queue to '$queueName'."
        }

        if ($existingQueue) {
            Write-Output "Queue '$queueName' is already installed."
        }
        else {
            $createdPort = $false
            try {
                $existingPort = Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue
                if (-not $existingPort) {
                    Add-PrinterPort -Name $portName
                    $createdPort = $true
                }
                elseif ($existingPort.PortMonitor -ne 'Local Monitor') {
                    throw "Port '$portName' exists but is not managed by Windows Local Monitor."
                }

                Add-Printer -Name $queueName -DriverName $driverName -PortName $portName
                Write-Output "Installed '$queueName'. Keep PsvPrint.Client running while printing."
            }
            catch {
                if ($createdPort) {
                    Remove-PrinterPort -Name $portName -ErrorAction SilentlyContinue
                }
                throw
            }
        }

        $script:queueConfigured = $true

        Write-Output 'Queue configured. Existing print jobs and the running Print Spooler were left uninterrupted.'
    }
}
catch {
    $exitCode = 1
    Write-Output "ERROR: $($_.Exception.Message)"
    if ($script:policyChangedThisRun -and -not $script:queueConfigured) {
        try { Restore-PsvMxdwOutputFormat }
        catch { Write-Output "WARNING: Could not restore the previous MXDW output-format setting: $($_.Exception.Message)" }
    }
    elseif ($script:policyBackupCreatedThisRun -and (Test-Path -LiteralPath $policyBackupPath)) {
        Remove-Item -LiteralPath $policyBackupPath -Force -ErrorAction SilentlyContinue
    }
}
finally {
    if ($transcriptStarted) {
        Stop-Transcript | Out-Null
    }
}

exit $exitCode

