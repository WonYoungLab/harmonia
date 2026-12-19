param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  $flags=@('/nologo','/optimize+','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/resource:Harmonia-0.7.html,app','/resource:RealChoir\Stage\Ay-Linda-Amiga.wav,song','/resource:RealChoir\CREDITS.md,credit')
  if($Test){$flags+=@('/define:TEST','/target:exe','/resource:Online-Test.html,test','/out:Harmonia-OnlineTest.exe')}
  else{$flags+=@('/target:winexe','/out:Harmonia-0.7.exe')}
  & $compiler @flags Harmonia-0.7.cs
  if($LASTEXITCODE){throw 'Build failed'}
} finally {Pop-Location}
