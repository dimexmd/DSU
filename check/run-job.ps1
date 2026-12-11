# Temporary test helper (branch winget-not-found only): runs DSU's elevated worker on one job.
param([string]$Exe, [string]$Scope, [string]$Expect, [string]$Installed = 'machine', [switch]$ExpectFail)
$dir = Join-Path $env:RUNNER_TEMP ("job-" + [guid]::NewGuid())
New-Item -ItemType Directory $dir | Out-Null
$progress = Join-Path $dir 'progress.jsonl'
'' | Set-Content $progress
$job = @{
  ProgressFile = $progress
  DeleteShortcuts = $false
  Items = @(@{ Id = '7zip.7zip'; Name = '7-Zip'; Source = 'winget'; Install = $false;
               InstalledScope = $Installed; Options = @{ Scope = $Scope; Interactive = $false; SkipHash = $false } })
}
$jobFile = Join-Path $dir 'job.json'
$job | ConvertTo-Json -Depth 5 | Set-Content $jobFile -Encoding utf8
$p = Start-Process -FilePath (Resolve-Path $Exe) -ArgumentList '--worker', "`"$jobFile`"" -PassThru -Wait
"worker exit: $($p.ExitCode)"
Get-Content $progress | Where-Object { $_ -and $_ -notmatch '"Phase":"(download|install)"' }
# keep the final event: the screenshot step turns these into journal lines
Get-Content $progress | Where-Object { $_ -match '"State":[45],' } | Add-Content (Join-Path $env:RUNNER_TEMP 'final-events.jsonl')
$ver = (Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' | Get-ItemProperty |
        Where-Object { $_.DisplayName -like '7-Zip*' } | Sort-Object { [version]$_.DisplayVersion } -Descending | Select-Object -First 1).DisplayVersion
"7-Zip version now: $ver"
if ($ExpectFail) {
  if (-not (Get-Content $progress | Where-Object { $_ -match '"State":5,' })) { throw "expected a failure" }
  return
}
$done = Get-Content $progress | Where-Object { $_ -match '"State":4' }
if (-not $done -or $ver -notlike "$Expect*") { throw "update did not finish as expected" }
