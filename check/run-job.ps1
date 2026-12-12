# Temporary test helper (branch winget-byname only): runs DSU's elevated worker on one winget job.
param([string]$Exe, [string]$Id, [string]$Source = 'winget')
$dir = Join-Path $env:RUNNER_TEMP ("job-" + [guid]::NewGuid())
New-Item -ItemType Directory $dir | Out-Null
$progress = Join-Path $dir 'progress.jsonl'
'' | Set-Content $progress
$job = @{ ProgressFile = $progress; DeleteShortcuts = $false
  Items = @(@{ Id = $Id; Name = $Id; Source = $Source; Install = $false; InstalledScope = '';
               Options = @{ Scope = ''; Interactive = $false; SkipHash = $false } }) }
$jobFile = Join-Path $dir 'job.json'
$job | ConvertTo-Json -Depth 5 | Set-Content $jobFile -Encoding utf8
$p = Start-Process -FilePath (Resolve-Path $Exe) -ArgumentList '--worker', "`"$jobFile`"" -PassThru -Wait
"worker exit: $($p.ExitCode)"
Get-Content $progress | Where-Object { $_ -and $_ -notmatch '"Phase":"(install|download)"' } | Select-Object -Last 10
