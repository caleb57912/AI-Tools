# Checks Lesson Player in the real Microsoft Edge and Google Chrome, with no window showing. Exit code 0 means everything passed.
# Needs Node.js. The one package it downloads only drives the browser and is not part of the tool
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
npm ci --no-audit --no-fund
if ($LASTEXITCODE) { Write-Host 'The test package did not download'; exit $LASTEXITCODE }
node tests.js msedge chrome
exit $LASTEXITCODE
