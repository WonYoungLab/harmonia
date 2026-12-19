$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  & .\Build-Harmonia.ps1 -Test
  $browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
  if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
  $profile=Join-Path $env:TEMP ("harmonia-"+[guid]::NewGuid())
  $log=Join-Path $env:TEMP ("harmonia-"+[guid]::NewGuid()+'.txt')
  $serverProc=Start-Process -FilePath ".\Harmonia-Test.exe" -ArgumentList '--serve' -WindowStyle Hidden -PassThru -RedirectStandardOutput $log
  Start-Sleep -Seconds 1
  if($serverProc.HasExited){throw "Server startup failed $($serverProc.ExitCode)"}
  $arguments = @('--headless','--disable-gpu','--no-first-run','--disable-background-networking','--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--autoplay-policy=no-user-gesture-required','--mute-audio',"--user-data-dir=`"$profile`"","http://localhost:38462/test")
  $browserProc=Start-Process -FilePath $browser -ArgumentList $arguments -WindowStyle Hidden -PassThru
  if(!$serverProc.WaitForExit(130000)){throw 'Test timeout'}
  $serverProc.WaitForExit()
  $result=Get-Content -Raw -LiteralPath $log
  if(!$result -or !$result.StartsWith('PASS')){throw "Failed: $result"}
  Write-Output $result
} finally {
  foreach($p in @($browserProc,$serverProc)){if($p -and !$p.HasExited){$p.Kill()}}
  Pop-Location
}
