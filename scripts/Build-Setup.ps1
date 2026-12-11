param([ValidateSet('Host','Client','Both')][string]$Role = 'Both')
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $roles = @($Role)
    if ($Role -eq 'Both') { $roles = @('Host','Client') }
    foreach ($item in $roles) {
        & dotnet publish "src/PsvPrint.$item/PsvPrint.$item.csproj" -c Release -r win-x64 --self-contained true -o "artifacts/$item-SetupPayload"
        if ($LASTEXITCODE) { throw 'Application publish failed' }
        Copy-Item -LiteralPath LICENSE,THIRD_PARTY_NOTICES.md -Destination "artifacts/$item-SetupPayload" -Force
        Copy-Item -LiteralPath licenses -Destination "artifacts/$item-SetupPayload" -Recurse -Force
        Compress-Archive -Path "artifacts\$item-SetupPayload\*" -DestinationPath "artifacts\PSV-$item-SetupPayload.zip" -CompressionLevel Fastest -Force
        & dotnet publish src/PsvPrint.Setup/PsvPrint.Setup.csproj -c Release -r win-x64 --self-contained true "-p:Role=$item" -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -o "artifacts/$item-SetupExe"
        if ($LASTEXITCODE) { throw 'Setup publish failed' }
        Copy-Item "artifacts\$item-SetupExe\PSV-$item-Setup.exe" "artifacts\PSV-$item-Setup.exe" -Force
    }
}
finally { Pop-Location }
