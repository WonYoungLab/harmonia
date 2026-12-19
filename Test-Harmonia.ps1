$ErrorActionPreference = "Stop"
$browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
$server = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$server.Start()
$port = $server.LocalEndpoint.Port
$profile = Join-Path $env:TEMP ("harmonia-test-" + [guid]::NewGuid())
$html = Get-Content -LiteralPath (Join-Path $PSScriptRoot Harmonia.html) -Raw -Encoding UTF8
$test = @'
<!doctype html><meta charset="utf-8"><iframe src="/app"></iframe><iframe src="/app"></iframe>
<script>
async function run(){
 const [a,b]=[frames[0],frames[1]];
 const sleep=ms=>new Promise(r=>setTimeout(r,ms));
 const el=(w,id)=>w.document.getElementById(id);
 const click=(w,id)=>el(w,id).click();
 async function until(fn,label){
   for(let i=0;i<120;i++){if(fn())return;await sleep(100)}
   throw Error(label+' '+[a,b].map(w=>el(w,'note').textContent+' '+el(w,'progress').textContent).join(' '));
 }
 const both=fn=>[a,b].every(fn);
 for(const w of [a,b]){
   const Base=w.RTCPeerConnection;
   w.RTCPeerConnection=class extends Base{constructor(...args){super(...args);w.testPC=this}};
   click(w,'start');
 }
 await until(()=>both(w=>!el(w,'invite').disabled),'prepare');
 click(a,'invite');
 await until(()=>el(a,'out').value,'offer');
 el(b,'incoming').value=el(a,'out').value;click(b,'apply');
 await until(()=>el(b,'out').value,'answer');
 el(a,'incoming').value=el(b,'out').value;click(a,'apply');
 await until(()=>both(w=>!el(w,'mute').disabled),'connect');
 if(!both(w=>!w.document.querySelector('button.on')))throw Error('initial mute');
 async function energy(){
   return Promise.all([a,b].map(async w=>{
     const stats=await w.testPC.getStats();
     return [...stats.values()].find(s=>s.type==='inbound-rtp' && s.kind==='audio')?.totalAudioEnergy;
   }));
 }
 await sleep(1200);
 const silent=await energy();
 if(!silent.every(e=>e<0.000001))throw Error('unexpected initial audio '+silent);
 for(const w of [a,b])click(w,'mute');
 await until(()=>both(w=>el(w,'codec').textContent.toLowerCase()==='audio/opus' && el(w,'loss').textContent.includes('%') && el(w,'remote').currentTime>0),'audio');
 await sleep(1500);
 const active=await energy();
 if(!active.every(e=>e>0.00001))throw Error('missing signal '+active);
 for(const w of [a,b])click(w,'mute');
 await sleep(700);
 const before=await energy();
 await sleep(1100);
 const after=await energy();
 if(!after.every((e,i)=>e-before[i]<0.000001))throw Error('mute failed '+before+' '+after);
 const results=[a,b].map(w=>['format','codec','packets','rtt','jitter','loss'].map(id=>el(w,id).textContent));
 for(const w of [a,b])w.closeRoom();
 return 'PASS '+JSON.stringify({results,silent,active,before,after});
}
onload=()=>run().catch(e=>'FAIL '+e).then(result=>fetch('/result?'+encodeURIComponent(result)));
</script>
'@
try {
  $arguments = @('--headless','--disable-gpu','--no-first-run','--disable-background-networking','--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--autoplay-policy=no-user-gesture-required','--mute-audio',"--user-data-dir=`"$profile`"","http://127.0.0.1:$port/")
  $proc = Start-Process -FilePath $browser -ArgumentList $arguments -WindowStyle Hidden -PassThru
  $deadline = (Get-Date).AddSeconds(55)
  while ((Get-Date) -lt $deadline) {
    if (!$server.Pending()) { Start-Sleep -Milliseconds 50; continue }
    $client = $server.AcceptTcpClient()
    try {
      $stream = $client.GetStream()
      $stream.ReadTimeout = 2000
      $reader = [IO.StreamReader]::new($stream)
      try { $line = $reader.ReadLine() } catch { continue }
      if (!$line) {continue}
      $path = $line.Split(' ')[1]
      while ($reader.ReadLine()) {}
      $body = switch ($path) { '/' {$test} '/app' {$html} default {''} }
      $bytes = [Text.Encoding]::UTF8.GetBytes($body)
      $header = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Type: text/html; charset=utf-8`r`nContent-Length: $($bytes.Length)`r`nConnection: close`r`n`r`n")
      $stream.Write($header,0,$header.Length)
      $stream.Write($bytes,0,$bytes.Length)
      if ($path.StartsWith('/result?')) {
        $result = [Uri]::UnescapeDataString($path.Substring(8))
        if (!$result.StartsWith('PASS ')) {throw $result}
        Write-Output $result
        return
      }
    } finally { $client.Dispose() }
  }
  throw 'Browser test timed out'
} finally {
  $server.Stop()
  if ($proc -and !$proc.HasExited) { $proc.Kill() }
}
