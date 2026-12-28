# Builds DICOM Viewer and runs every automated check. Exit code 0 means everything passed
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot\..\source"
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force ..\bin | Out-Null

& $csc /noconfig '@build.rsp'
if ($LASTEXITCODE) { Write-Host 'The app did not build'; exit $LASTEXITCODE }
& $csc /noconfig '@..\tests\build.rsp'
if ($LASTEXITCODE) { Write-Host 'The tests did not build'; exit $LASTEXITCODE }

# The tests need a folder that doesn't exist yet
$work = Join-Path ([IO.Path]::GetTempPath()) "dicom-viewer-test-$([guid]::NewGuid())"
& ..\bin\Tests.exe $work
$code = $LASTEXITCODE
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
exit $code
