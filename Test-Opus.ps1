$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /out:Harmonia-OpusTest.exe /resource:NativeOpus\opus.dll,libopus /resource:NativeOpus\Choir.pcm,voices /platform:x64 /codepage:65001 /optimize+ /r:System.Drawing.dll /r:System.Windows.Forms.dll NativeOpus\Benchmark.cs NativeOpus\OpusTrial.cs NativeOpus\Playout.cs
  if($LASTEXITCODE){throw 'Build failed'}
  & .\Harmonia-OpusTest.exe
  if($LASTEXITCODE){throw 'Test failed'}
} finally {Pop-Location}
