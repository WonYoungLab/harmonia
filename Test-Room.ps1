$ErrorActionPreference = "Stop"
$browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
$server = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$server.Start()
$port = $server.LocalEndpoint.Port
$profile = Join-Path $env:TEMP ("harmonia-test-" + [guid]::NewGuid())
$html = Get-Content -LiteralPath (Join-Path $PSScriptRoot Harmonia-0.2.html) -Raw -Encoding UTF8
$test = @'
<!doctype html><meta charset="utf-8"><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe>
<script>
async function run(){
 const ws=Array.from({length:8},(_,i)=>frames[i]),a=ws[0];
 const sleep=ms=>new Promise(r=>setTimeout(r,ms));
 const el=(w,id)=>w.document.getElementById(id);
 const click=(w,id)=>el(w,id).click();
 async function until(fn,label){
   for(let i=0;i<180;i++){if(fn())return;await sleep(100)}
   throw Error(label+' '+ws.map(w=>el(w,'note').textContent+el(w,'state').textContent).join(' '));
 }
 for(const w of ws){
   w.pcs=[];
   const Base=w.RTCPeerConnection;
   w.RTCPeerConnection=class extends Base{constructor(...args){super(...args);w.pcs.push(this)}};
   click(w,'start');
 }
 await until(()=>ws.every(w=>!el(w,'host').disabled),'prepare');
 click(a,'host');
 const full=n=>ws.slice(0,n).every(w=>w.pcs.filter(p=>p.connectionState==='connected').length===n-1);
 for(let i=1;i<8;i++){
   const b=ws[i];
   click(b,'invite');
   await until(()=>el(b,'out').value,'request');
   el(a,'incoming').value=el(b,'out').value;
   const prev=el(a,'out').value;
   click(a,'apply');
   await until(()=>el(a,'out').value!==prev,'approval');
   el(b,'incoming').value=el(a,'out').value;
   click(b,'apply');
   await until(()=>full(i+1),'connect '+(i+1));
 }
 if(!el(a,'apply').disabled)throw Error('capacity');
 async function energy(){
   return Promise.all(ws.flatMap(w=>w.pcs).map(async p=>{
     const stats=await p.getStats();
     return [...stats.values()].find(s=>s.type==='inbound-rtp' && s.kind==='audio')?.totalAudioEnergy;
   }));
 }
 await sleep(1300);
 const silent=await energy();
 if(!silent.every(e=>e<0.000001))throw Error('initial audio');
 for(const w of ws)click(w,'mute');
 await sleep(2800);
 const active=await energy();
 const count=active.filter(e=>e>0.00001).length;
 if(count!==56)throw Error('signals '+count);
 for(const w of ws)click(w,'mute');
 await sleep(1200);
 const before=await energy();
 await sleep(1100);
 const after=await energy();
 if(!after.every((e,i)=>e-before[i]<0.000001))throw Error('mute failed');
 a.document.querySelector('article:last-child button').click();
 await until(()=>full(7)&&ws[7].pcs.every(p=>p.connectionState==='closed'),'remove');
 for(const w of ws)w.closeRoom();
 return 'PASS 2-8 members, 56 signals, mute, capacity control, remove to 7';
}
onload=()=>run().catch(e=>'FAIL '+e).then(result=>fetch('/result?'+encodeURIComponent(result)));
</script>
'@
try {
  $arguments = @('--headless','--disable-gpu','--no-first-run','--disable-background-networking','--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--autoplay-policy=no-user-gesture-required','--mute-audio',"--user-data-dir=`"$profile`"","http://127.0.0.1:$port/")
  $proc = Start-Process -FilePath $browser -ArgumentList $arguments -WindowStyle Hidden -PassThru
  $deadline = (Get-Date).AddSeconds(90)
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
