param([Parameter(Mandatory=$true)][string]$AppDirectory)
$ErrorActionPreference = 'Stop'
$AppDirectory = (Resolve-Path $AppDirectory).Path
$env:ARCH = 'x64'
$env:EMBY_PLAYER_SMOKE_READY = Join-Path $env:RUNNER_TEMP "emby-ready-$env:ARCH.txt"
Remove-Item $env:EMBY_PLAYER_SMOKE_READY -ErrorAction SilentlyContinue
$env:EMBY_PLAYER_SMOKE_VIDEO = Join-Path $env:RUNNER_TEMP "emby-sample-$env:ARCH.avi"
if (!(Get-Command ffmpeg -ErrorAction SilentlyContinue)) { choco install ffmpeg -y --no-progress; if ($LASTEXITCODE) { throw 'ffmpeg installation failed' }; $env:Path += ";C:\ProgramData\chocolatey\bin" }
& ffmpeg -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=320x180:rate=15' -t 12 -c:v mpeg4 -q:v 5 $env:EMBY_PLAYER_SMOKE_VIDEO
if ($LASTEXITCODE -ne 0) { throw 'Unable to generate local video fixture' }
$logPath = Join-Path $env:LOCALAPPDATA 'EmbyPlayer/logs/startup.log'
Remove-Item $logPath -ErrorAction SilentlyContinue
$dumpDir = Join-Path $env:RUNNER_TEMP 'emby-crash-dumps'
New-Item -ItemType Directory -Force $dumpDir | Out-Null
$werKey = 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\EmbyPlayer.exe'
try {
  New-Item -Path $werKey -Force | Out-Null
  New-ItemProperty -Path $werKey -Name DumpFolder -Value $dumpDir -PropertyType ExpandString -Force | Out-Null
  New-ItemProperty -Path $werKey -Name DumpType -Value 1 -PropertyType DWord -Force | Out-Null
  New-ItemProperty -Path $werKey -Name DumpCount -Value 2 -PropertyType DWord -Force | Out-Null
} catch { Write-Warning "Unable to configure WER: $($_.Exception.GetType().Name)" }
$startedAt = Get-Date
$p = Start-Process (Join-Path $AppDirectory "EmbyPlayer.exe") -WorkingDirectory $AppDirectory -PassThru
try {
  $deadline = (Get-Date).AddSeconds(180)
  while (!(Test-Path $env:EMBY_PLAYER_SMOKE_READY) -and (Get-Date) -lt $deadline) {
    $p.Refresh()
    if ($p.HasExited) { throw "Startup/playback smoke process exited before completing: $($p.ExitCode)" }
    Start-Sleep -Seconds 1
  }
  if (!(Test-Path $env:EMBY_PLAYER_SMOKE_READY)) { throw 'App did not finish home navigation and decoded-video smoke test' }
  Start-Sleep -Seconds 3
  $p.Refresh()
  if ($p.HasExited) { throw "App crashed after startup: $($p.ExitCode)" }
} finally {
  $log = Join-Path $env:LOCALAPPDATA 'EmbyPlayer/logs/startup.log'
  if (Test-Path $log) { Get-Content $log }
  Get-ChildItem (Split-Path $log) -Filter "mpv-smoke-*.log" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "Fixture engine log: $($_.Name)"; Get-Content $_.FullName -Tail 200 }
  if ($p.HasExited -and $p.ExitCode -ne 0) {
    Write-Host ('Windows exit code: 0x{0:X8}' -f $p.ExitCode)
    Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=$startedAt;Id=1000,1001,1026} -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'EmbyPlayer\.exe' } | Select-Object -First 6 TimeCreated,Id,Message | Format-List
    $cdb = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cdb) {
      Get-ChildItem $dumpDir -Filter '*.dmp' | ForEach-Object {
        & $cdb.FullName -z $_.FullName -c ".symfix; .exr -1; !analyze -v; q"
      }
    } else { Write-Warning 'Windows debugger not available; raw crash dumps are not published.' }
  }
  if (!$p.HasExited) { Stop-Process -Id $p.Id -Force }
  Remove-Item $werKey -Recurse -Force -ErrorAction SilentlyContinue
  Remove-Item $dumpDir -Recurse -Force -ErrorAction SilentlyContinue
  Remove-Item Env:EMBY_PLAYER_SMOKE_READY,Env:EMBY_PLAYER_SMOKE_VIDEO -ErrorAction SilentlyContinue
}
