# Builds Password Cleanup Tool and checks that its window opens. Exit code 0 means it passed.
# It does not check the results the app gives, such as which passwords count as reused
$ErrorActionPreference = 'Stop'
$out = "$PSScriptRoot\..\bin\test"

# This also downloads the one build package the app needs
dotnet build "$PSScriptRoot\..\source" -c Release -o $out
if ($LASTEXITCODE) { Write-Host 'The app did not build'; exit $LASTEXITCODE }

$app = Start-Process "$out\PasswordCleanupTool.exe" -PassThru
for ($i = 0; $i -lt 30 -and -not $app.HasExited -and -not $app.MainWindowTitle; $i++) { Start-Sleep 1; $app.Refresh() }
if ($app.HasExited) { Write-Host "The app closed on start with exit code $($app.ExitCode)"; exit 1 }
$title = $app.MainWindowTitle
Stop-Process $app
if ($title -notlike 'Password Cleanup Tool*') { Write-Host "The app window did not open. Title: '$title'"; exit 1 }
Write-Host "Opened: $title"
