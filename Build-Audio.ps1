param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  $compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  $flags=@('/nologo','/codepage:65001','/unsafe+','/platform:x64','/r:System.Drawing.dll','/optimize+','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/resource:Harmonia-0.8.html,app','/resource:RealChoir\Stage\Ay-Linda-Amiga.wav,song','/resource:RealChoir\CREDITS.md,credit')
  if($Test){$flags+=@('/define:TEST','/target:exe','/resource:Audio-Test.html,test','/out:Harmonia-AudioTest.exe')}
  else{$flags+=@('/target:winexe','/out:Harmonia-0.8.exe')}
  & $compiler @flags Harmonia-0.8.cs AudioLab.cs
  if($LASTEXITCODE){throw 'Build failed'}
} finally {Pop-Location}
