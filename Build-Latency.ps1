param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  $flags=@('/nologo','/define:BRIDGE;LATENCY','/codepage:65001','/unsafe+','/platform:x64','/r:System.Drawing.dll','/optimize+','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/resource:Harmonia-0.10.html,app','/resource:RealChoir\Stage\Ay-Linda-Amiga.wav,song','/resource:RealChoir\CREDITS.md,credit')
  if($Test){$flags+=@('/define:TEST;BRIDGE;LATENCY','/target:exe','/resource:Latency-Test.html,test','/out:Harmonia-LatencyTest.exe')}
  else{$flags+=@('/target:winexe','/out:Harmonia-0.10.exe')}
  & $compiler @flags Harmonia-0.10.cs AudioLab.cs VoiceBridge10.cs
  if($LASTEXITCODE){throw 'Build failed'}
} finally {Pop-Location}
