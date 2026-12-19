param([switch]$MixedAdaptive)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
$assembly=[Reflection.Assembly]::LoadFile((Join-Path $PSScriptRoot 'Harmonia-0.13.exe'))
$type=$assembly.GetType('OpusWindow',$true)
$form=[Activator]::CreateInstance($type)
$form.ShowInTaskbar=$false
$form.Opacity=0
$timer=New-Object System.Windows.Forms.Timer
$timer.Interval=250
$script:limit=[DateTime]::UtcNow.AddSeconds(45)
$script:success=$false
$form.add_Shown({
  if($MixedAdaptive){
    foreach($field in 'scenario','buffer'){
      $type.GetField($field,'Instance,NonPublic').GetValue($form).SelectedIndex=1
    }
  }
  $type.GetField('run','Instance,NonPublic').GetValue($form).PerformClick()
  $timer.Start()
})
$timer.add_Tick({
  $result=$type.GetField('received','Instance,NonPublic').GetValue($form)
  if($result.Enabled -or [DateTime]::UtcNow -gt $script:limit){
    $timer.Stop()
    $script:success=$result.Enabled
    if($script:success -and $MixedAdaptive){
      $trial=$type.GetField('result','Instance,NonPublic').GetValue($form)
      $script:success=$trial.BufferState.Dropped -gt 0 -and $trial.BufferState.Holds -gt 0 -and $trial.BufferState.Holds -eq $trial.BufferState.Recovered -and $trial.Timeline.Length -eq 3841964
    }
    $form.Close()
  }
})
[Windows.Forms.Application]::Run($form)
$timer.Dispose()
if(!$script:success){throw 'Opus window test failed'}
Write-Output "PASS Opus window and 20s trial, mixed adaptive = $MixedAdaptive"
