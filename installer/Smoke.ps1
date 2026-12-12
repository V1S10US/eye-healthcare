$ErrorActionPreference = 'Stop'
$process = Start-Process (Join-Path $PSScriptRoot 'EyeHealthcare.App.exe') -ArgumentList '--smoke' -PassThru
if (!$process.WaitForExit(115000)) { throw 'Smoke test timed out. Check the desktop.' }
if ($process.ExitCode -ne 0) { throw "Smoke test failed with code $($process.ExitCode)" }
Write-Host 'PASS: full desktop coverage, closing cancellation, automatic release and history.'
