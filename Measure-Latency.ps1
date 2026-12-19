param([ValidateRange(1,10)][int]$Rounds=1,[ValidateRange(0,7200)][int]$Seconds=0)
$ErrorActionPreference='Stop'
function Get-MiddleValue([int[]]$Values){
    $sorted=@($Values | Sort-Object)
    return $sorted[[int][Math]::Floor($sorted.Length/2)]
}
$results=for($i=1;$i -le $Rounds;$i++){
    $raw=(& "$PSScriptRoot\Test-Latency.ps1" -Seconds $Seconds | Out-String)
    if($raw -notmatch 'snapshots ([0-9:/]+) local ([0-9/]+) queues ([0-9/]+) bridge pulse ms ([0-9/]+) underflows'){
        throw "Incomplete timing measurements: $raw"
    }
    $checks=$Matches[1].Split('/')
    $sender=[int[]]$Matches[2].Split('/')
    $queues=[int[]]$Matches[3].Split('/')
    $total=[int[]]$Matches[4].Split('/')
    if($total.Length -ne 14 -or $sender.Length -ne 14 -or $checks.Length -ne 3){throw 'Incomplete samples'}
    foreach($mode in 0,1){
        $prev=[int[]]$checks[$mode].Split(':')
        $next=[int[]]$checks[$mode+1].Split(':')
        $range=(7*$mode)..(7*$mode+6)
        [pscustomobject]@{
            Round=$i
            Mode=@('auto','short')[$mode]
            LocalTrackMedianMs=Get-MiddleValue $sender[$range]
            ReceiverMedianMs=Get-MiddleValue $total[$range]
            ReceiverMaxMs=($total[$range] | Measure-Object -Maximum).Maximum
            QueueMedianMs=Get-MiddleValue $queues[$range]
            Underruns=$next[0]-$prev[0]
            OverflowTrims=$next[1]-$prev[1]
            DroppedPackets=$next[2]-$prev[2]
            MissingMs=$next[3]-$prev[3]
            ReceiverSamplesMs=$total[$range] -join '/'
            SenderSamplesMs=$sender[$range] -join '/'
        }
    }
}
$path=Join-Path $PSScriptRoot ('Latency-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.csv')
$results | Export-Csv -NoTypeInformation -Encoding UTF8 -LiteralPath $path
$results | Format-List
Write-Output $path
