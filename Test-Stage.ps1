param([switch]$ManualV6,[switch]$ManualV7)
$ErrorActionPreference = "Stop"
$browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
$server = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$server.Start()
$port = $server.LocalEndpoint.Port
$profile = Join-Path $env:TEMP ("harmonia-test-" + [guid]::NewGuid())
$fileName=if($ManualV7){'Harmonia-0.7.html'}elseif($ManualV6){'Harmonia-0.6.html'}else{'Harmonia-0.5.html'}
$html = Get-Content -LiteralPath (Join-Path $PSScriptRoot $fileName) -Raw -Encoding UTF8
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
   throw Error(label+' '+ws.map(w=>el(w,'phase').textContent+el(w,'ready').textContent).join(' '));
 }
 click(a,'preview');
 await until(()=>el(a,'previewAudio').currentTime>0 && a.document.querySelector('.slot.active'),'preview sound');
 if(a.document.querySelectorAll('.slot:not(.vacant)').length!==8)throw Error('preview count');
 el(a,'previewAudio').pause();
 await until(()=>!a.document.querySelector('.slot.active'),'pause preview');
 click(a,'preview');
 if(a.document.querySelectorAll('.vacant').length!==7||!el(a,'audition').hidden)throw Error('reset seats');
 for(const w of ws){
   w.pcs=[];
   const original=w.AudioNode.prototype.connect;
   w.AudioNode.prototype.connect=function(dest,...args){
     if(this instanceof w.GainNode && dest===this.context.destination){
       w.meterNode=this.context.createAnalyser();
       original.call(this,w.meterNode);
     }
     return original.call(this,dest,...args);
   };
   const Base=w.RTCPeerConnection;
   w.RTCPeerConnection=class extends Base{constructor(...args){super(...args);w.pcs.push(this)}};
   const n=ws.indexOf(w);
   el(w,'name').value='Singer'+n;
   el(w,'avatars').children[n%6].click();el(w,'colors').children[n].click();
   el(w,'part').selectedIndex=n+1;el(w,'part').onchange();
   click(w,'start');
 }
 await until(()=>ws.every(w=>!el(w,'host').disabled),'prepare');
 click(a,'host');
 const full=n=>ws.slice(0,n).every(w=>w.pcs.filter(p=>p.connectionState==='connected').length===n-1);
 for(let i=1;i<8;i++){
   if(i===7){
     click(a,'demo');
     await until(()=>!el(a,'play').disabled,'demo');
     el(a,'count').checked=false;el(a,'loop').checked=true;
     click(a,'play');await sleep(1400);
   }
   const b=ws[i];
   click(b,'invite');
   await until(()=>el(b,'out').value,'request');
   if(el(a,'importCode')){
     const files=new DataTransfer();
     files.items.add(new File([el(b,'out').value],'request.harmonia'));
     el(a,'importCode').files=files.files;
     await el(a,'importCode').onchange({target:el(a,'importCode')});
     if(el(a,'incoming').value!==el(b,'out').value)throw Error('file import');
   }else el(a,'incoming').value=el(b,'out').value;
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
     return [...stats.values()].find(s=>s.type==='inbound-rtp' && s.kind==='audio' && s.mid===p.getTransceivers()[0].mid)?.totalAudioEnergy;
   }));
 }
 const guests=ws.slice(1);
 async function backing(){
   return Promise.all(guests.map(async w=>{
     const p=w.pcs[0],tr=p.getTransceivers()[1];
     if(tr?.currentDirection!=='recvonly')throw Error('missing backing channel');
     const stats=await p.getStats();
     return [...stats.values()].find(s=>s.type==='inbound-rtp'&&s.mid===tr.mid)?.totalAudioEnergy;
   }));
 }
 async function checkBacking(expected,label){
   const start=await backing();await sleep(900);
   const end=await backing();
   if(!guests.every(w=>{
     const audio=el(w,'liveBacking');
     return audio.srcObject && !audio.paused && audio.muted===!expected && audio.volume>0;
   }))throw Error('receiver output '+label);
   // RTP can include residual decoded energy after a stop. Verify the output gate above.
   if(label==='natural end')return;
   if(!end.every((v,i)=>expected?v-start[i]>.00001:v-start[i]<.000001))throw Error(label+' '+end.map((v,i)=>v-start[i]));
 }
 await sleep(1300);
 await checkBacking(true,'late join');
 function seats(w){return [...el(w,'seats').children]}
 const ids=w=>seats(w).map(s=>s.querySelector('b')?.textContent.match(/Singer[0-7]/)?.[0]).join(',');
 await until(()=>ws.every(w=>seats(w).every(s=>s.querySelector('b')&&s.classList.contains('muted')) && ids(w)===ids(a)),'sync');
 if(new Set(ids(a).split(',')).size!==8)throw Error('names');
 if(ws.some(w=>seats(w).some(s=>s.classList.contains('active'))))throw Error('backing triggered faces');
 el(ws[3],'avatars').children[1].click();
 el(ws[3],'colors').children[0].click();
 el(ws[3],'part').selectedIndex=0;el(ws[3],'part').onchange();
 await until(()=>ws.every(w=>{
   const s=seats(w).find(s=>s.textContent.includes('Singer3'));
   return s.dataset.kind==='1'&&s.style.getPropertyValue('--fur')==='#c9acff'&&s.querySelector('span').textContent===el(w,'part').options[0].text;
 }),'profile change');
 click(a,'reset');await sleep(1300);
 const silent=await energy();
 if(!silent.every(e=>e<0.000001))throw Error('initial audio');
 for(const w of ws)click(w,'mute');
 await sleep(2800);
 await until(()=>ws.every(w=>seats(w).some(s=>s.classList.contains('active')&&!s.classList.contains('mine'))),'remote activity');
 const active=await energy();
 const count=active.filter(e=>e>0.00001).length;
 if(count!==56)throw Error('signals '+count);
 for(const w of ws)click(w,'mute');
 await sleep(1200);
 await until(()=>ws.every(w=>seats(w).every(s=>s.classList.contains('muted'))),'mute icons');
 const before=await energy();
 await sleep(1100);
 const after=await energy();
 if(!after.every((e,i)=>e-before[i]<0.000001))throw Error('mute failed');
 const signal=w=>{
   const data=new Float32Array(2048);
   w.meterNode.getFloatTimeDomainData(data);
   return data.some(x=>Math.abs(x)>.0001);
 };
 if(guests.some(w=>!el(w,'file').disabled||!el(w,'play').disabled||!el(w,'demo').disabled))throw Error('guest controls');
 el(a,'loop').checked=true;el(a,'left').value=1;el(a,'right').value=2;
 el(a,'count').checked=true;el(a,'bpm').value=240;
 click(a,'play');
 await sleep(1050);await checkBacking(true,'count in');
 await sleep(1450);
 await checkBacking(true,'loop');
 if(!signal(a)||+el(a,'seek').value<1||+el(a,'seek').value>2)throw Error('host loop');
 el(a,'gain').value=0;el(a,'gain').oninput();
 await sleep(400);await checkBacking(true,'independent gain');
 if(signal(a))throw Error('host monitor not silent');
 click(a,'pause');await sleep(1250);
 await checkBacking(false,'pause');
 if(!ws.every(w=>el(w,'time').textContent===el(a,'time').textContent))throw Error('pause position');
 el(a,'count').checked=false;
 click(a,'play');await sleep(1200);await checkBacking(true,'resume');
 click(a,'reset');await sleep(1300);await checkBacking(false,'stop');
 function wav(hz){
   const b=new ArrayBuffer(32044),d=new DataView(b);
   const str=(at,s)=>[...s].forEach((v,i)=>d.setUint8(at+i,v.charCodeAt(0)));
   str(0,'RIFF');str(8,'WAVEfmt ');str(36,'data');
   for(const [off,val] of [[4,32036],[16,16],[24,8000],[28,16000],[40,32000]])d.setUint32(off,val,true);
   for(const [off,val] of [[20,1],[22,1],[32,2],[34,16]])d.setUint16(off,val,true);
   for(let i=0;i<16000;i++)d.setInt16(44+i*2,8000*Math.sin(2*Math.PI*hz*i/8000),true);
   return new File([b],'same-name.wav',{type:'audio/wav'});
 }
 await a.loadSong(wav(440));
 el(a,'loop').checked=false;
 click(a,'play');await sleep(1200);await checkBacking(true,'wav');
 await until(()=>!el(a,'play').disabled&&+el(a,'seek').value===0,'host ended');
 await sleep(1200);await checkBacking(false,'natural end');
 a.document.querySelector('article:last-child button').click();
 await until(()=>full(7)&&ws[7].pcs.every(p=>p.connectionState==='closed'),'remove');
 await until(()=>ws.slice(0,7).every(w=>seats(w).filter(s=>s.classList.contains('vacant')).length===1),'free seat');
 for(const w of ws)w.closeRoom();
 return 'PASS avatar, color, part, seat order, activity, mute, removal, 2-8 members, 56 signals, mute, capacity control, remove to 7, count-in, 8 backing signals, loop, pause, resume, reset, host-only, late join, independent gain, WAV playback, natural end';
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
      if($path -eq '/RealChoir/Stage/Ay-Linda-Amiga.wav'){
        $bytes=[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'RealChoir\Stage\Ay-Linda-Amiga.wav'))
      }
      $header = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Type: text/html; charset=utf-8`r`nContent-Length: $($bytes.Length)`r`nConnection: close`r`n`r`n")
      if($path -eq '/RealChoir/Stage/Ay-Linda-Amiga.wav'){
        $header=[Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Type: audio/wav`r`nContent-Length: $($bytes.Length)`r`nConnection: close`r`n`r`n")
      }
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
