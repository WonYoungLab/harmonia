$ErrorActionPreference='Stop'
$assembly=[Reflection.Assembly]::LoadFile((Join-Path $PSScriptRoot 'Harmonia-0.13.exe'))
$type=$assembly.GetType('Playout',$true)
foreach($ms in 5,10,20){
  $delay=[int](20/$ms)
  $queue=[Activator]::CreateInstance($type,@($ms,4,$false,$false))
  # Frame 1 arrives before frame 0. Frame 0 just meets the deadline.
  for($tick=0;$tick -le $delay+3;$tick++){
    if($tick -eq 1){$queue.Schedule(0,1,1,$tick,[byte[]](0,0,0,0,11),1)}
    if($tick -eq $delay){
      $queue.Schedule(0,1,0,$tick,[byte[]](0,0,0,0,10),1)
      $queue.Schedule(0,1,0,$tick,[byte[]](0,0,0,0,99),1)
    }
    if($tick -eq $delay+3){
      $queue.Schedule(0,1,2,$tick,[byte[]](0,0,0,0,12),1)
      $queue.Schedule(0,1,3,$tick,[byte[]](0,0,0,0,13),1)
    }
    if($queue.Tick($tick)){
      if($tick -ne $queue.Next+$delay){throw 'Deadline mismatch'}
      $data=$queue.Take(0,1)
      if($queue.Next -eq 2){
        if($null -ne $data){throw 'Expected PLC'}
      }elseif($data[0] -ne 10+$queue.Next){throw 'Sequence mismatch'}
      $queue.Next++
    }
  }
  if($queue.Next -ne 4 -or $queue.Concealed -ne 1 -or $queue.Late -ne 1 -or
     $queue.Reordered -ne 1 -or $queue.Duplicates -ne 1){throw 'Counter mismatch'}
}
Write-Output 'PASS 5/10/20 ms order, duplicate, exact deadline, late discard, PLC and recovery'
# Exercise the source scheduler without device timing or Opus processing.
$source=Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'NativeOpus\Playout.cs')
$cases=Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'NativeOpus\PlayoutChecks.cs')
Add-Type -TypeDefinition ($source + [Environment]::NewLine + $cases)
[PlayoutChecks]::Run()
