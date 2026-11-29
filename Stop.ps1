$projectRoot = [System.IO.Path]::GetFullPath($PSScriptRoot)
$targetExecutable = Join-Path $projectRoot 'release\SmartLightingIoT.exe'
Get-Process -Name SmartLightingIoT -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $targetExecutable } | Stop-Process
