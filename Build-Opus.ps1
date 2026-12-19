param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  $flags=@('/nologo','/resource:NativeOpus\opus.dll,libopus','/resource:NativeOpus\Choir.pcm,voices','/resource:NativeOpus\LICENSE.txt,opuslicense','/resource:NativeOpus\CREDITS.md,choircredit','/define:BRIDGE;LATENCY;OPUSLAB','/codepage:65001','/unsafe+','/platform:x64','/r:System.Drawing.dll','/optimize+','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/resource:Harmonia-0.10.html,app','/resource:ChoirCheck.html,choircheck','/resource:RealChoir\Stage\Ay-Linda-Amiga.wav,song','/resource:RealChoir\CREDITS.md,credit')
  if($Test){$flags+=@('/define:TEST;BRIDGE;LATENCY;OPUSLAB','/target:exe','/resource:Latency-Test.html,test','/out:Harmonia-LatencyTest.exe')}
  else{$flags+=@('/target:winexe','/out:Harmonia-0.13.exe')}
  & $compiler @flags Harmonia-0.10.cs AudioLab.cs VoiceBridge10.cs NativeOpus\OpusTrial.cs NativeOpus\Playout.cs NativeOpus\OpusWindow.cs
  if($LASTEXITCODE){throw 'Build failed'}
} finally {Pop-Location}
