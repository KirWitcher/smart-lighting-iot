$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$executable = Join-Path $projectRoot 'release\SmartLightingIoT.exe'
if (-not (Test-Path -LiteralPath $executable)) { throw 'Программа не собрана. См. README_RU.md.' }
$address = 'http://localhost:5080'
try {
    $probe = Invoke-RestMethod "$address/health" -TimeoutSec 2
    if ($probe.product -eq 'SmartLightingIoT') {
        Start-Process $address
        exit
    }
} catch { }
Start-Process -FilePath $executable -WorkingDirectory (Join-Path $projectRoot 'release') -ArgumentList '--urls', $address -WindowStyle Hidden -RedirectStandardOutput (Join-Path $projectRoot 'release\server.log') -RedirectStandardError (Join-Path $projectRoot 'release\server-error.log')
Start-Sleep -Seconds 3
Start-Process $address
$accounts = Join-Path $projectRoot 'release\data\FIRST-RUN-ACCOUNTS.txt'
if (Test-Path -LiteralPath $accounts) { Start-Process notepad.exe -ArgumentList ('"' + $accounts + '"') }
