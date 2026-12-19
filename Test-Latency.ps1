param([ValidateRange(0,7200)][int]$Seconds=0,[switch]$Opus)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  if($Opus){ & .\Build-Opus.ps1 -Test }else{ & .\Build-Latency.ps1 -Test }
  $browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
  if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
  $profile=Join-Path $env:TEMP ("harmonia-"+[guid]::NewGuid())
  $log=Join-Path $env:TEMP ("harmonia-"+[guid]::NewGuid()+'.txt')
  $serverProc=Start-Process -FilePath ".\Harmonia-LatencyTest.exe" -ArgumentList '--serve' -WindowStyle Hidden -PassThru -RedirectStandardOutput $log
  $otherProc=Start-Process -FilePath ".\Harmonia-LatencyTest.exe" -ArgumentList '--second','--serve' -WindowStyle Hidden -PassThru
  Start-Sleep -Seconds 1
  if($otherProc.HasExited){throw 'Shared test server failed'}
  if($serverProc.HasExited){throw "Server startup failed $($serverProc.ExitCode)"}
  $arguments = @('--headless','--disable-gpu','--no-first-run','--disable-background-networking','--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--autoplay-policy=no-user-gesture-required','--mute-audio',"--user-data-dir=`"$profile`"","http://localhost:38502/test")
  $arguments[-1]+="?seconds=$Seconds"
  $browserProc=Start-Process -FilePath $browser -ArgumentList $arguments -WindowStyle Hidden -PassThru
  if(!$serverProc.WaitForExit(200000+1100*$Seconds)){throw 'Test timeout'}
  $serverProc.WaitForExit()
  $result=Get-Content -Raw -LiteralPath $log
  if(!$result -or !$result.StartsWith('PASS')){throw "Failed: $result"}
  if($Opus -and !$result.Contains('manual pair, voice and backing CSV OK')){throw 'Missing PC test'}
  Write-Output $result
} finally {
  foreach($p in @($browserProc,$serverProc,$otherProc)){if($p -and !$p.HasExited){$p.Kill()}}
  Pop-Location
}
