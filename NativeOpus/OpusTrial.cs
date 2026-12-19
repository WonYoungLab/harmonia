using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using System.Text;

static class OpusNative {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern IntPtr LoadLibraryEx(string path,IntPtr reserved,uint flags);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
 static extern IntPtr GetProcAddress(IntPtr handle,string name);
 delegate IntPtr NewEncoder(int rate,int channels,int application,out int error);
 delegate IntPtr NewDecoder(int rate,int channels,out int error);
 delegate int Control(IntPtr state,int op,int value);
 delegate int Query(IntPtr state,int op,out int value);
 delegate IntPtr Version();
 public delegate int Encoder(IntPtr state,short[] pcm,int size,[Out] byte[] payload,int limit);
 public delegate int Decoder(IntPtr state,byte[] packet,int bytes,[Out] short[] pcm,int size,int fec);
 public delegate void Destroy(IntPtr state);
 public static Encoder Encode;
 public static Decoder Decode;
 public static Destroy FreeEnc,FreeDec;
 static IntPtr module;
 static T Proc<T>(string name) where T:class {
    var p=GetProcAddress(module,name);
    if(p==IntPtr.Zero)throw new MissingMethodException(name);
    return (T)(object)Marshal.GetDelegateForFunctionPointer(p,typeof(T));
 }
 public static byte[] Read(string key){
    using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream(key))
    using(var buffer=new MemoryStream()){file.CopyTo(buffer);return buffer.ToArray();}
 }
 public static string Load(){
    if(module==IntPtr.Zero){
      byte[] lib=Read("libopus");
      string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Harmonia","Opus-1.6.1.4","opus.dll");
      Directory.CreateDirectory(Path.GetDirectoryName(file));
      if(!File.Exists(file)){
        var temp=file+"."+Guid.NewGuid().ToString("N");
        File.WriteAllBytes(temp,lib);
        try{File.Move(temp,file);}catch(IOException){if(!File.Exists(file))throw;File.Delete(temp);}
      }
      using(var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
        if(stream.Length!=lib.Length)throw new InvalidDataException("Opus DLL 크기 오류");
        for(int i=0;i<lib.Length;i++)if(stream.ReadByte()!=lib[i])throw new InvalidDataException("Opus DLL 불일치");
        module=LoadLibraryEx(file,IntPtr.Zero,0x1100);
        if(module==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
      }
    }
    Encode=Proc<Encoder>("opus_encode");Decode=Proc<Decoder>("opus_decode");
    FreeEnc=Proc<Destroy>("opus_encoder_destroy");FreeDec=Proc<Destroy>("opus_decoder_destroy");
    return Marshal.PtrToStringAnsi(Proc<Version>("opus_get_version_string")());
 }
 public static IntPtr MakeEncoder(int kbps,out int look){
   int err;
   IntPtr enc=Proc<NewEncoder>("opus_encoder_create")(48000,1,2051,out err);
   if(err!=0||enc==IntPtr.Zero)throw new Exception("Opus encoder "+err);
   try{
     var set=Proc<Control>("opus_encoder_ctl");
     if(set(enc,4002,kbps*1000)!=0||set(enc,4010,6)!=0||
        Proc<Query>("opus_encoder_ctl")(enc,4027,out look)!=0)throw new Exception("Opus settings");
     return enc;
   }catch{FreeEnc(enc);throw;}
 }
 public static IntPtr MakeDecoder(){
   int err;var dec=Proc<NewDecoder>("opus_decoder_create")(48000,1,out err);
   if(err!=0||dec==IntPtr.Zero)throw new Exception("Opus decoder "+err);
   return dec;
 }
}

sealed class OpusTrial {
 const int Frames=48000*20;
 [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
 [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
 public Playout BufferState;
 public string Summary,Report;
 public byte[] Source,Received,Timeline;
 // Reconstruct the playout clock for listening. Keep the aligned rendering
 // separate for sample correlation and matching the v0.12 baseline.
 static float[] Render(float[] input,Playout buffer,int frame,int look){
   int initial=(int)buffer.Wait[0]*48;
   int length=Frames+(int)buffer.Wait[buffer.Wait.Length-1]*48;
   var result=new float[length*2];
   int delay=initial;
   for(int n=0;n<buffer.Wait.Length;n++){
     int start=Math.Max(0,n*frame-look),end=Math.Min(Frames,(n+1)*frame-look);
     int next=(int)buffer.Wait[n]*48;
     if(next>delay){
       // Extend the preceding sound with a crossfade into its recent history.
       int extra=next-delay,fade=Math.Min(240,Math.Max(0,start-extra));
       for(int i=-fade;i<extra;i++)for(int c=0;c<2;c++){
         int dst=2*(start+delay+i)+c;
         float w=i>=0?1:(float)(i+fade)/fade;
         result[dst]=(1-w)*result[dst]+w*input[2*Math.Max(0,start+i-extra)+c];
       }
     }
     for(int i=start;i<end;i++)for(int c=0;c<2;c++){
       int dst=2*(i+next)+c;
       float w=next<delay?(float)(i-start)/frame:1;
       result[dst]=(1-w)*result[dst]+w*input[2*i+c];
     }
     delay=next;
   }
   return result;
 }
 readonly IntPtr[] enc=new IntPtr[8];
 readonly IntPtr[,] dec=new IntPtr[8,8];
 readonly Socket[] sockets=new Socket[8];
 readonly EndPoint[] addresses=new EndPoint[8];
 static double Percentile(double[] a,double p){return a[(int)Math.Ceiling(a.Length*p)-1];}
 static byte[] Wav(float[] samples,double gain){
   using(var s=new MemoryStream())
   using(var w=new BinaryWriter(s)){
     w.Write(0x46464952);w.Write(36+samples.Length*2);w.Write(0x45564157);w.Write(0x20746D66);
     w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(48000);w.Write(192000);w.Write((short)4);w.Write((short)16);
     w.Write(0x61746164);w.Write(samples.Length*2);
     foreach(float x in samples)w.Write((short)Math.Round(x*gain));
     return s.ToArray();
   }
 }
 static void Add(float[] bus,int singer,int sample,short value){
   float pan=(singer-3.5f)/7;
   bus[2*sample]+=value*(1-pan);
   bus[2*sample+1]+=value*(1+pan);
 }
 public void Run(int ms,int kbps,Action<int> progress,Func<bool> cancel,bool impaired=false,bool adaptive=false){
   if((ms!=5&&ms!=10&&ms!=20)||(kbps!=64&&kbps!=96))throw new ArgumentException();
   string version=OpusNative.Load();
   byte[] raw=OpusNative.Read("voices");
   if(raw.Length!=8*Frames*2)throw new InvalidDataException();
   bool timer=false;
   try{
     int look=0;
     for(int i=0;i<8;i++){
       enc[i]=OpusNative.MakeEncoder(kbps,out look);
       sockets[i]=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
       sockets[i].Bind(new IPEndPoint(IPAddress.Loopback,0));
       addresses[i]=sockets[i].LocalEndPoint;
       for(int j=0;j<8;j++)if(i!=j)dec[i,j]=OpusNative.MakeDecoder();
     }
     int frame=48*ms,rounds=(Frames+look+frame-1)/frame;
     var local=new float[Frames*2];var remote=new float[Frames*2];
     var input=new short[frame];var output=new short[frame];
     var payload=new byte[1500];var wire=new byte[1508];
     var latencies=new double[rounds];var buffer=BufferState=new Playout(ms,rounds,impaired,adaptive);
     int ticks=rounds+Playout.MaxDelayMs/ms;
     var work=new double[ticks];
     var mask=new int[rounds,8];var encoded=new int[rounds,8];
     long bytes=0,received=0,lost=0;int late=0;
     EndPoint from=new IPEndPoint(IPAddress.Any,0);
     timer=timeBeginPeriod(1)==0;
     var clock=Stopwatch.StartNew();
     for(int n=0;n<ticks;n++){
       if(cancel())throw new OperationCanceledException();
       double due=(n+1)*ms;
       while(clock.Elapsed.TotalMilliseconds<due){
         if(due-clock.Elapsed.TotalMilliseconds>1.4)Thread.Sleep(1);else Thread.SpinWait(40);
       }
       double begin=clock.Elapsed.TotalMilliseconds;
       if(n<rounds)
       for(int src=0;src<8;src++){
         int offset=n*frame;
         if(offset<Frames)Buffer.BlockCopy(raw,2*(src*Frames+offset),input,0,frame*2);
         else Array.Clear(input,0,frame);
         int size=OpusNative.Encode(enc[src],input,frame,payload,payload.Length);
         if(size<=0)throw new Exception("Encode "+size);
         bytes+=size;
         encoded[n,src]=size;
         wire[0]=(byte)src;wire[1]=(byte)n;wire[2]=(byte)(n>>8);wire[3]=13;
         Buffer.BlockCopy(payload,0,wire,4,size);
         for(int dst=0;dst<8;dst++)if(src!=dst)sockets[src].SendTo(wire,size+4,SocketFlags.None,addresses[dst]);
         if(offset<Frames)for(int k=0;k<frame;k++)Add(local,src,offset+k,input[k]);
       }
       for(int dst=0;dst<8;dst++){
         var sock=sockets[dst];int all=255^(1<<dst);
         while(sock.Poll(n<rounds&&mask[n,dst]!=all?500:0,SelectMode.SelectRead)){
           int len=sock.ReceiveFrom(wire,ref from);
           int src=wire[0],seq=wire[1]+256*wire[2];
           if(len<=4||src>=8||src==dst||wire[3]!=13||seq>n||seq>=rounds||
              (mask[seq,dst]&(1<<src))!=0||!addresses[src].Equals(from)||len!=encoded[seq,src]+4)continue;
           mask[seq,dst]|=1<<src;
           received++;
           buffer.Schedule(src,dst,seq,n,wire,len-4);
         }
       }
       if(buffer.Tick(n))for(int pass=0;pass<(buffer.CatchUp?2:1);pass++){
         int seq=buffer.Next;
         for(int dst=0;dst<8;dst++)for(int src=0;src<8;src++)if(src!=dst){
           var data=buffer.Take(src,dst);
           int got=OpusNative.Decode(dec[src,dst],data,data==null?0:data.Length,output,frame,0);
           if(got!=frame)throw new Exception("Decode "+got);
           MixReceived(remote,src,dst,seq*frame-look,output);
         }
         latencies[seq]=clock.Elapsed.TotalMilliseconds-seq*ms+look/48.0;
         buffer.Next++;
       }
       double end=clock.Elapsed.TotalMilliseconds;
       work[n]=end-begin;
       if(end>due+ms)late++;
       if(n%Math.Max(1,200/ms)==0)progress(100*n/ticks);
     }
     lost=rounds*56L-received;
     if(buffer.Next!=rounds||buffer.Concealed!=lost+buffer.Dropped+buffer.Late)throw new Exception("Packet count mismatch");
     Array.Sort(latencies);Array.Sort(work);
     double peak=1,aa=0,bb=0,ab=0;
     for(int i=0;i<local.Length;i++){
       peak=Math.Max(peak,Math.Max(Math.Abs(local[i]),Math.Abs(remote[i])));
       aa+=(double)local[i]*local[i];bb+=(double)remote[i]*remote[i];ab+=(double)local[i]*remote[i];
     }
     if(aa<=0||bb<=0)throw new Exception("No audio");
     Timeline=Wav(Render(remote,buffer,frame,look),29000.0/peak);
     Source=Wav(local,29000.0/peak);Received=Wav(remote,29000.0/peak);
     var waits=(double[])buffer.Wait.Clone();
     Array.Sort(waits);
     double median=Percentile(waits,.5),p95=Percentile(waits,.95);
     Summary=String.Format("8명 · 56경로   UDP 손실 {0}   모의 손실 {1}   지각 {2}\r\nPLC {3}프레임 · 최장 {4} ms   대기 중앙값 / P95 {5} / {6} ms\r\n로컬 추정 P95 {7:F2} ms   주기 초과 {8} / {9}   확장/회수 {10}/{11} ms",lost,buffer.Dropped,buffer.Late,buffer.Concealed,buffer.Longest*ms,median,p95,Percentile(latencies,.95),late,ticks,buffer.Holds*ms,buffer.Recovered*ms);
     Report=String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:F2},{4},{5},{6},{7},{8:F2},{9:F2},{10:F2},{11:F2},{12:F2},{13:F5}",version,ms,kbps,bytes*8.0/(8*rounds*ms),received,lost,late,ticks,look/48.0,Percentile(work,.5),Percentile(work,.95),Percentile(latencies,.5),Percentile(latencies,.95),ab/Math.Sqrt(aa*bb));
     Report+=String.Format(CultureInfo.InvariantCulture,",{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12}",impaired?"mixed":"clean",adaptive?"adaptive":"fixed",Playout.Seed,buffer.Dropped,buffer.Reordered,buffer.Duplicates,buffer.Late,buffer.Concealed,buffer.Runs,buffer.Longest*ms,median,p95,buffer.Holds*ms);
     Report+=","+(buffer.Recovered*ms)+","+(int)buffer.Wait[rounds-1];
     progress(100);
   }finally{
     if(timer)timeEndPeriod(1);
     for(int i=0;i<8;i++){
       if(sockets[i]!=null)sockets[i].Dispose();
       if(enc[i]!=IntPtr.Zero)OpusNative.FreeEnc(enc[i]);
       for(int j=0;j<8;j++)if(dec[i,j]!=IntPtr.Zero)OpusNative.FreeDec(dec[i,j]);
     }
   }
 }
 static void MixReceived(float[] mix,int src,int dst,int start,short[] pcm){
   if(dst!=(src==0?1:0))return;
   for(int i=0;i<pcm.Length;i++)if(start+i>=0&&start+i<Frames)Add(mix,src,start+i,pcm[i]);
 }
}
