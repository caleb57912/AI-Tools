# Builds Email Header Analyzer and runs every automated check. Exit code 0 means everything passed.
# Give it a folder to keep the pictures the tests take of the window: run.ps1 C:\some\folder
param([string]$Pictures)
$ErrorActionPreference = 'Stop'
$out = "$PSScriptRoot\..\bin\test"

# This also downloads the one build package the app needs
dotnet build $PSScriptRoot -c Release -o $out
if ($LASTEXITCODE) { Write-Host 'The tests did not build'; exit $LASTEXITCODE }

$work = if ($Pictures) { $Pictures } else { Join-Path ([IO.Path]::GetTempPath()) "email-header-analyzer-test-$([guid]::NewGuid())" }
& "$out\Tests.exe" $work
$code = $LASTEXITCODE
if (-not $Pictures) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
