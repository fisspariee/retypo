# Publishes a signed release to GitHub.
#   .\release.ps1 -Version 2.4.0 [-Notes "what's new"] [-DryRun]
# Needs: gh (logged in) and the signing key from .\Retypo.Tests --release-keygen (kept outside the repo).
param([Parameter(Mandatory)][string]$Version, [string]$Notes = "", [switch]$DryRun, [string]$Mirror = "")
# -Mirror owner/repo: also publish there (2.5.7 only: copies up to 2.5.6 look for updates in fisspariee/retypo-releases).
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$repo = (Select-String -Path Shared\Release.cs -Pattern 'Repo = "([^"]+)"').Matches[0].Groups[1].Value
$csproj = (Select-String -Path Retypo\Retypo.csproj -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value
if ($csproj -ne $Version) { throw "Retypo.csproj has version $csproj, not ${Version}: bump <Version> in Retypo\Retypo.csproj and Setup\RetypoSetup.csproj first" }

.\build.ps1
$out = Join-Path $PSScriptRoot "dist\release-$Version"
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item dist\Retypo.exe, dist\RetypoSetup.exe $out -Force
dotnet run --project Retypo.Tests -c Release --no-build -- --release-sign $out $Version
if ($LASTEXITCODE -ne 0) { throw "signing failed" }

$files = "Retypo.exe", "RetypoSetup.exe", "retypo-release.txt", "retypo-release.sig" | ForEach-Object { Join-Path $out $_ }
if ($DryRun) { "Dry run: files ready in $out"; return }
$body = if ($Notes) { $Notes } else { "Retypo $Version" }
$body += "`n`nСкачайте **RetypoSetup.exe** и запустите. Установщик сам скачает Retypo и .NET 10 и проверит подписи."
gh release create "v$Version" $files --repo $repo --title "Retypo $Version" --notes $body
if ($Mirror) { gh release create "v$Version" $files --repo $Mirror --title "Retypo $Version" --notes ($body + "`n`nНовые версии и исходный код: https://github.com/$repo") }
