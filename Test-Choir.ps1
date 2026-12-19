$ErrorActionPreference = "Stop"
$browser = "C:\Program Files\Google\Chrome\Application\chrome.exe"
if (!(Test-Path $browser)) { $browser = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }
$server = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$server.Start()
$port = $server.LocalEndpoint.Port
$profile = Join-Path $env:TEMP ("harmonia-test-" + [guid]::NewGuid())
$html = Get-Content -LiteralPath (Join-Path $PSScriptRoot Harmonia-0.4.html) -Raw -Encoding UTF8
$test = @'
<!doctype html><meta charset="utf-8"><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe><iframe src="/app"></iframe>
<script>
// Original 8-part vocalise for the 8 bars of Dawn. Pitches in MIDI units.
// Each singer has a unique range, vocal tract size, vibrato and phrasing.
const score=[
 ['36','43','45','41','38','43','41','36'],
 ['48 43','47 43','48 52','48 45','50 45','47 50','48 45','48'],
 ['52','50 55','52 48','53 52','53 57','53 50','53 57','52'],
 ['55 60','55','57 60','57 53','57 60','59 55','57 55','55'],
 ['60','59 62','60 57','60 62','62 60','62 59','60 57','60'],
 ['64 62','62 59','64 60','65 64','65 62','65 62','65 60','64'],
 ['67','67 65','64 67','69 65','65 69','67 65','65 69','67'],
 ['72 71 67 64','67 69 71 67','69 72 71 69','72 69 67 65','69 72 74 72','71 69 67 71','72 69 65 67','72']
];
const sr=24000, two=2*Math.PI;
const vowels=[[355,835,2330],[720,1170,2650],[510,905,2460],[490,1810,2540]];
function singer(index){
 const pcm=new Float32Array(sr*16), scale=.86+index*.038;
 const tableSize=1024, cache=new Map();
 function table(note,v){
   const id=note*4+v;
   if(cache.has(id))return cache.get(id);
   const wave=new Float32Array(tableSize),fund=440*2**((note-69)/12);
   let power=0;
   for(let k=1;k*fund<6500;k++){
     const f=fund*k;
     const peaks=vowels[v].map((center,i)=>[1.65,.83,.42][i]/(1+((f-center*scale)/[105,128,200][i])**2));
     const amp=(.085+peaks[0]+peaks[1]+peaks[2]+.19/(1+((f-3150*scale)/260)**2))/k**.84;
     power+=amp*amp;
     for(let n=0;n<tableSize;n++)wave[n]+=amp*Math.sin(two*n*k/tableSize+.22*Math.sin(k+index));
   }
   for(let n=0;n<tableSize;n++)wave[n]/=Math.sqrt(power);
   cache.set(id,wave);return wave;
 }
 let phase=index/8,seed=1234+index*1301,previous;
 const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296-.5);
 const delay=[0,1,2,3,0,1,2,0][index];
 score[index].forEach((notes,bar)=>{
   if(bar<delay)return;
   const list=notes.split(' ').map(Number),len=2/list.length;
   list.forEach((note,j)=>{
     const start=Math.round(sr*(bar*2+j*len+.022+.025*rand()));
     const dur=len-(bar===7?.19:.035);
     const vowel=[0,2,1,2,3,2,1,1][bar];
     const attack=table(note,0),body=table(note,vowel);
     const drift=rand()*.12;
     for(let n=0;n<dur*sr;n++){
       const t=n/sr,abs=(start+n)/sr;
       const vib=.125*Math.sin(two*(4.8+.125*index)*abs+index)*Math.min(1,t*3.8);
       const scoop=((previous??note-.6)-note)*Math.exp(-t*57);
       const pitch=note+vib+scoop+drift+.026*Math.sin(8*abs+index);
       phase=(phase+440*2**((pitch-69)/12)/sr)%1;
       const q=phase*tableSize,k=Math.floor(q),z=(k+1)%tableSize;
       const mix=Math.min(1,t*7);
       const tone=(attack[k]+(attack[z]-attack[k])*(q-k))*(1-mix)+(body[k]+(body[z]-body[k])*(q-k))*mix;
       const env=Math.sin(Math.PI*.5*Math.min(1,t/.064,(dur-t)/(bar===7?.44:.095)));
       pcm[start+n]=(.162+(index===7?.048:0))*(.9+.1*Math.sin(5*t))*env*(tone+.023*rand());
     }
     previous=note;
   });
 });
 return pcm;
}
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
 const parts=score.map((_,i)=>singer(i));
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
 received.push(guest.pcs[0].getTransceivers()[1].receiver.track);
 const inputs=received.map(track=>ctx.createMediaStreamSource(new MediaStream([track])));
 const processor='class Capture extends AudioWorkletProcessor{constructor(){super();this.frames=0;this.ch=Array.from({length:9},()=>new Float32Array(48000*18))}process(ins){const n=this.frames;for(let j=0;j<9;j++){const data=ins[j][0];if(data)this.ch[j].set(data,n)}this.frames+=128;if(this.frames===864000){this.port.postMessage(this.ch,this.ch.map(x=>x.buffer));return false}return true}}registerProcessor("capture",Capture)';
 await ctx.audioWorklet.addModule(URL.createObjectURL(new Blob([processor],{type:'text/javascript'})));
 click(a,'demo');await until(()=>!el(a,'play').disabled,'song');
 el(a,'count').checked=false;
 for(const w of ws)click(w,'mute');
 await sleep(650);
 const capture=new AudioWorkletNode(ctx,'capture',{numberOfInputs:9,numberOfOutputs:1,outputChannelCount:[1]});
 const result=new Promise(resolve=>capture.port.onmessage=e=>resolve(e.data));
 inputs.forEach((input,j)=>input.connect(capture,0,j));
 capture.connect(ctx.destination);
 click(a,'play');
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
 const reference=a.demoTrack().getChannelData(0);for(const w of ws)w.closeRoom();
 await ctx.close();
 const tracks=raw.map(ch=>{
   const out=new Float32Array(18*sr);
   for(let i=0;i<out.length;i++)out[i]=(ch[i*2]+ch[i*2+1])*.5;
   return out;
 });
 const rms=tracks.map(ch=>Math.sqrt(ch.reduce((s,x)=>s+x*x,0)/ch.length));
 const voice=rows.filter(r=>r.type==='voice'&&r.energy>.0001).length;
 const backing=rows.filter(r=>r.type==='backing'&&r.energy>.0001).length;
 const lost=rows.reduce((s,r)=>s+r.lost,0);
 const report={voice,backing,lost,rms,rows};
 await save('report',JSON.stringify(report,null,2));
 if(voice!==56||backing!==7||rms.some(x=>!(x>.001)))throw Error(JSON.stringify({voice,backing,rms}));
 await save('Dawn-Received',mix(tracks));
 await save('Dawn-Vocals',mix(tracks.slice(0,8)));
 await save('Dawn-Source',mix([...parts,reference]));
 for(let j=0;j<8;j++)await save('Part-'+(j+1),wave([tracks[j]],sr));
 return 'PASS '+JSON.stringify({voice,backing,lost,rms});
}
onload=()=>run().catch(e=>'FAIL '+e).then(result=>fetch('/result?'+encodeURIComponent(result)));
</script>
'@
$token=[guid]::NewGuid().ToString('N')
$test=$test.Replace('TOKEN',$token)
$dir=Join-Path $PSScriptRoot Samples
[void][IO.Directory]::CreateDirectory($dir)
try {
  $arguments = @('--headless','--disable-gpu','--no-first-run','--disable-background-networking','--use-fake-device-for-media-stream','--use-fake-ui-for-media-stream','--autoplay-policy=no-user-gesture-required','--mute-audio',"--user-data-dir=`"$profile`"","http://127.0.0.1:$port/")
  $proc = Start-Process -FilePath $browser -ArgumentList $arguments -WindowStyle Hidden -PassThru
  $deadline = (Get-Date).AddSeconds(150)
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
      if ($path -match "^/$token/save/(report|Part-[1-8]|Dawn-Received|Dawn-Vocals|Dawn-Source)$") {
        $id=$Matches[1]
        if ($request -notmatch '(?im)^Content-Length: (\d+)') {throw 'Length missing'}
        $length=[int]$Matches[1]
        if ($length -gt 3000000) {throw 'File too large'}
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
