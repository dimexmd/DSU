# Temporary test helper (branch chocolatey only): runs DSU's elevated worker on one Chocolatey job.
param([string]$Exe, [string]$Id, [switch]$Install, [switch]$ExpectFail)
$dir = Join-Path $env:RUNNER_TEMP ("job-" + [guid]::NewGuid())
New-Item -ItemType Directory $dir | Out-Null
$progress = Join-Path $dir 'progress.jsonl'
'' | Set-Content $progress
$job = @{
  ProgressFile = $progress
  DeleteShortcuts = $false
  Items = @(@{ Id = $Id; Name = $Id; Source = 'choco'; Install = [bool]$Install; InstalledScope = '';
               Options = @{ Scope = ''; Interactive = $false; SkipHash = $false } })
}
$jobFile = Join-Path $dir 'job.json'
$job | ConvertTo-Json -Depth 5 | Set-Content $jobFile -Encoding utf8
$p = Start-Process -FilePath (Resolve-Path $Exe) -ArgumentList '--worker', "`"$jobFile`"" -PassThru -Wait
"worker exit: $($p.ExitCode)"
Get-Content $progress | Where-Object { $_ -and $_ -notmatch '"Phase":"install"' } | Select-Object -Last 15
"download progress events: " + @(Get-Content $progress | Where-Object { $_ -match '"Phase":"download"' }).Count
# keep the final event: the screenshot step turns these into journal lines
Get-Content $progress | Where-Object { $_ -match '"State":[45],' } | ForEach-Object { "$Id`t$_" } | Add-Content (Join-Path $env:RUNNER_TEMP 'final-events.txt')
if ($ExpectFail) {
  if (-not (Get-Content $progress | Where-Object { $_ -match '"State":5,' })) { throw "expected a failure" }
  return
}
if (-not (Get-Content $progress | Where-Object { $_ -match '"State":4,' })) { throw "update did not finish" }
