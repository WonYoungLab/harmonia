param([switch]$Stage)
$ErrorActionPreference = "Stop"
$browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
$server = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$server.Start()
$port = $server.LocalEndpoint.Port
$profile = Join-Path $env:TEMP ("harmonia-test-" + [guid]::NewGuid())
$version=if($Stage){'Harmonia-0.5.html'}else{'Harmonia-0.4.html'}
$html = Get-Content -LiteralPath (Join-Path $PSScriptRoot $version) -Raw -Encoding UTF8
$test = @'
<!doctype html><meta charset="utf-8"><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe>
<script>
// MULTIVOX C1, Ay linda amiga. See RealChoir/CREDITS.md for source.
const sr=24000;
function wave(channels,rate){
 const frames=channels[0].length,n=channels.length,bytes=frames*n*2;
 const buf=new ArrayBuffer(44+bytes),v=new DataView(buf);
 function str(k,s){for(const c of s)v.setUint8(k++,c.charCodeAt(0))}
 str(0,'RIFF');str(8,'WAVEfmt ');str(36,'data');
 for(const [p,x] of [[4,36+bytes],[16,16],[24,rate],[28,rate*n*2],[40,bytes]])v.setUint32(p,x,true);
 for(const [p,x] of [[20,1],[22,n],[32,n*2],[34,16]])v.setUint16(p,x,true);
 for(let i=0;i<frames;i++)for(let j=0;j<n;j++)v.setInt16(44+(i*n+j)*2,Math.round(32767*Math.max(-1,Math.min(1,channels[j][i]))),true);
 return buf;
}
function mix(tracks){
 const channels=[0,1].map(()=>new Float32Array(tracks[0].length));
 tracks.forEach((track,j)=>{
   const pan=[0,-.23,.38,-.55,.6,-.38,.28,0,0][j];
   channels.forEach((out,c)=>{
     const level=Math.sqrt(.5+(c?pan:-pan)*.5)*(j===8?1.1:1);
     for(let i=0;i<out.length;i++)out[i]+=level*track[i];
   });
 });
 let peak=.01;
 for(const ch of channels)for(const x of ch)peak=Math.max(peak,Math.abs(x));
 for(const ch of channels)for(let i=0;i<ch.length;i++)ch[i]*=.90/peak;
 return wave(channels,sr);
}
async function save(id,bytes){
 const r=await fetch('/TOKEN/save/'+id,{method:'POST',body:bytes});
 if(!r.ok)throw Error('write '+id);
}
async function run(){
 const ws=Array.from({length:8},(_,i)=>frames[i]),a=ws[0];
 const sleep=ms=>new Promise(r=>setTimeout(r,ms));
 const el=(w,id)=>w.document.getElementById(id);
 const click=(w,id)=>el(w,id).click();
 async function until(fn,label){
   for(let i=0;i<180;i++){if(fn())return;await sleep(100)}
   throw Error(label+' '+ws.map(w=>el(w,'phase').textContent+el(w,'ready').textContent).join(' '));
 }
 const ctx=new AudioContext({sampleRate:48000});
 await ctx.resume();
 const parts=[];
 const ids=[1,4,5,8,10,12,15,16];
 for(const id of ids){
   const response=await fetch('/TOKEN/input/'+id);
   const buffer=await ctx.decodeAudioData(await response.arrayBuffer());
   const data=buffer.getChannelData(0);
   if(buffer.duration<70||buffer.duration>74)throw Error('length '+id);
   const pcm=new Float32Array(sr*74);
   let peak=.001,power=0;
   for(let i=0;i<Math.floor(data.length/2);i++){
     pcm[i]=(data[2*i]+data[2*i+1])/2;
     peak=Math.max(peak,Math.abs(pcm[i]));power+=pcm[i]**2;
   }
   const gain=Math.min(.92/peak,.095/Math.sqrt(power/pcm.length));
   for(let i=0;i<pcm.length;i++)pcm[i]*=gain;
   parts.push(pcm);
 }
 const sources=parts.map(pcm=>{
   const src=ctx.createBufferSource();
   src.buffer=ctx.createBuffer(1,pcm.length,sr);src.buffer.copyToChannel(pcm,0);
   const mic=ctx.createMediaStreamDestination();
   src.connect(mic);return {src,mic};
 });
 for(const [i,w] of ws.entries()){
   w.pcs=[];
   w.navigator.mediaDevices.getUserMedia=async()=>sources[i].mic.stream;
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

 const guest=ws[1];
 const received=[guest.pcs[0],...a.pcs].map(pc=>pc.getTransceivers()[0].receiver.track);

 const inputs=received.map(track=>ctx.createMediaStreamSource(new MediaStream([track])));
 const processor='class Capture extends AudioWorkletProcessor{constructor(){super();this.frames=0;this.ch=Array.from({length:8},()=>new Float32Array(48000*76))}process(ins){const n=this.frames;for(let j=0;j<8;j++){const data=ins[j][0];if(data)this.ch[j].set(data,n)}this.frames+=128;if(this.frames===3648000){this.port.postMessage(this.ch,this.ch.map(x=>x.buffer));return false}return true}}registerProcessor("capture",Capture)';
 await ctx.audioWorklet.addModule(URL.createObjectURL(new Blob([processor],{type:'text/javascript'})));
 for(const w of ws)click(w,'mute');
 await sleep(650);
 const capture=new AudioWorkletNode(ctx,'capture',{numberOfInputs:8,numberOfOutputs:1,outputChannelCount:[1]});
 const result=new Promise(resolve=>capture.port.onmessage=e=>resolve(e.data));
 inputs.forEach((input,j)=>input.connect(capture,0,j));
 capture.connect(ctx.destination);

 const when=ctx.currentTime+.85;
 sources.forEach(({src})=>src.start(when));
 const raw=await result;
 const rows=[];
 for(const [i,w] of ws.entries())for(const pc of w.pcs){
   const stats=await pc.getStats();
   stats.forEach(s=>{
     if(s.type!=='inbound-rtp'||s.kind!=='audio')return;
     rows.push({listener:i+1,type:s.mid===pc.getTransceivers()[0].mid?'voice':'backing',packets:s.packetsReceived,lost:s.packetsLost,energy:s.totalAudioEnergy,codec:stats.get(s.codecId)?.mimeType});
   });
 }
 for(const w of ws)w.closeRoom();
 await ctx.close();
 const tracks=raw.map(ch=>{
   const out=new Float32Array(76*sr);
   for(let i=0;i<out.length;i++)out[i]=(ch[i*2]+ch[i*2+1])*.5;
   return out;
 });
 const rms=tracks.map(ch=>Math.sqrt(ch.reduce((s,x)=>s+x*x,0)/ch.length));
 const voice=rows.filter(r=>r.type==='voice'&&r.energy>.0001).length;
 const backing=rows.filter(r=>r.type==='backing'&&r.energy>.0001).length;
 const lost=rows.reduce((s,r)=>s+r.lost,0);
 // One bit per received vocal, sampled every 100 ms for offline stage playback.
 const activity=Array.from({length:760},(_,i)=>tracks.reduce((bits,ch,k)=>{
   let power=0;
   for(let j=i*2400;j<(i+1)*2400;j++)power+=ch[j]*ch[j];
   return power>2400*.039**2?bits|(1<<k):bits;
 },0));
 const report={voice,backing,lost,rms,rows,activity:btoa(String.fromCharCode(...activity))};
 await save('report',JSON.stringify(report,null,2));
 if(voice!==56||rms.some(x=>!(x>.001)))throw Error(JSON.stringify({voice,backing,rms}));
 await save('Ay-Linda-Amiga',mix(tracks));
 await save('Before-WebRTC',mix(parts));
 return 'PASS '+JSON.stringify({voice,backing,lost,rms});
}
onload=()=>run().catch(e=>'FAIL '+e).then(result=>fetch('/result?'+encodeURIComponent(result)));
</script>
'@
$token=[guid]::NewGuid().ToString('N')
$test=$test.Replace('TOKEN',$token)
$dir=Join-Path $PSScriptRoot RealChoir
if($Stage){$dir=Join-Path $dir Stage}
[void][IO.Directory]::CreateDirectory($dir)
try {
  $arguments = @('--headless','--disable-gpu','--no-first-run','--disable-background-networking','--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--autoplay-policy=no-user-gesture-required','--mute-audio',"--user-data-dir=`"$profile`"","http://127.0.0.1:$port/")
  $proc = Start-Process -FilePath $browser -ArgumentList $arguments -WindowStyle Hidden -PassThru
  $deadline = (Get-Date).AddSeconds(240)
  while ((Get-Date) -lt $deadline) {
    if (!$server.Pending()) { Start-Sleep -Milliseconds 50; continue }
    $client = $server.AcceptTcpClient()
    try {
      $stream = $client.GetStream()
      $stream.ReadTimeout = 2000
      $request = ''
      try {
        while (!$request.EndsWith("`r`n`r`n") -and $request.Length -lt 16384) {
          $c=$stream.ReadByte()
          if ($c -lt 0) {break}
          $request += [char]$c
        }
      } catch {continue}
      if (!$request) {continue}
      $path=$request.Split(' ')[1]
      if ($path -match "^/$token/save/(report|Ay-Linda-Amiga|Before-WebRTC)$") {
        $id=$Matches[1]
        if ($request -notmatch '(?im)^Content-Length: (\d+)') {throw 'Length missing'}
        $length=[int]$Matches[1]
        if ($length -gt 8500000) {throw 'File too large'}
        $buffer=New-Object byte[] $length
        $i=0
        while($i -lt $length){
          $read=$stream.Read($buffer,$i,$length-$i)
          if ($read -le 0) {throw 'Short write'}
          $i+=$read
        }
        $ext=if($id -eq 'report'){'.json'}else{'.wav'}
        [IO.File]::WriteAllBytes((Join-Path $dir ($id+$ext)),$buffer)
      }
      $body = switch ($path) { '/' {$test} '/app' {$html} default {''} }
      $bytes = [Text.Encoding]::UTF8.GetBytes($body)
      if ($path -match "^/$token/input/(1|4|5|8|10|12|15|16)$") {
        $bytes=[IO.File]::ReadAllBytes("$env:TEMP\Harmonia-Multivox-17058101\s$($Matches[1]).wav")
      }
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
