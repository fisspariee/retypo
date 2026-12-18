# Builds dist\Retypo.exe
#   .\build.ps1                 small exe (~6 MB), needs the .NET 10 Desktop Runtime (already on this PC)
#   .\build.ps1 -SelfContained  bigger exe that runs on any Windows 10/11 x64 PC without installing anything
param([switch]$SelfContained)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$sc = if ($SelfContained) { "true" } else { "false" }
dotnet publish Retypo\Retypo.csproj -c Release -r win-x64 --self-contained $sc `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$sc -p:DebugType=none -o dist
if ($LASTEXITCODE -ne 0) { throw "build failed" }

# Reuse the dev config (with your API keys) if dist has none yet.
if ((Test-Path config.json) -and -not (Test-Path dist\config.json)) { Copy-Item config.json dist\config.json }
Get-Item dist\Retypo.exe | ForEach-Object { "Done: $($_.FullName) ($([math]::Round($_.Length / 1MB, 1)) MB)" }
