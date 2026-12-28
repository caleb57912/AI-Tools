# Builds Blackout Snip and runs every automated check. Exit code 0 means everything passed
# -Pictures: a folder to keep pictures of the window in
param([string]$Pictures)
$ErrorActionPreference = 'Stop'

# The app goes in bin, and the tests in a folder of their own
$app = Join-Path $PSScriptRoot '../bin'
$out = Join-Path $PSScriptRoot 'bin'
dotnet build (Join-Path $PSScriptRoot '../source/BlackoutSnip.csproj') -c Release -o $app
if ($LASTEXITCODE) { Write-Host 'The app did not build'; exit $LASTEXITCODE }
dotnet build (Join-Path $PSScriptRoot 'Tests.csproj') -c Release -o $out
if ($LASTEXITCODE) { Write-Host 'The tests did not build'; exit $LASTEXITCODE }

$work = if ($Pictures) { $Pictures } else { Join-Path ([IO.Path]::GetTempPath()) "blackout-snip-pictures-$([guid]::NewGuid())" }
New-Item -ItemType Directory -Force $work | Out-Null
$options = @((Join-Path $PSScriptRoot 'samples'), '--pictures', $work)

# The clipboard check replaces whatever was copied, so it only runs on GitHub's computers
if ($env:CI) { $options += '--clipboard' }
& (Join-Path $out 'Tests.exe') @options
$code = $LASTEXITCODE
if (-not $Pictures) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
