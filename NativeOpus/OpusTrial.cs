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
 public string Summary,Report;
 public byte[] Source,Received;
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
 public void Run(int ms,int kbps,Action<int> progress,Func<bool> cancel){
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
     var latencies=new double[rounds];var work=new double[rounds];
     var mask=new int[8];var encoded=new int[8];
     long bytes=0,received=0,lost=0;int late=0;
     EndPoint from=new IPEndPoint(IPAddress.Any,0);
     timer=timeBeginPeriod(1)==0;
     var clock=Stopwatch.StartNew();
     for(int n=0;n<rounds;n++){
       if(cancel())throw new OperationCanceledException();
       double due=(n+1)*ms;
       while(clock.Elapsed.TotalMilliseconds<due){
         if(due-clock.Elapsed.TotalMilliseconds>1.4)Thread.Sleep(1);else Thread.SpinWait(40);
       }
       double begin=clock.Elapsed.TotalMilliseconds;
       Array.Clear(mask,0,8);
       for(int src=0;src<8;src++){
         int offset=n*frame;
         if(offset<Frames)Buffer.BlockCopy(raw,2*(src*Frames+offset),input,0,frame*2);
         else Array.Clear(input,0,frame);
         int size=OpusNative.Encode(enc[src],input,frame,payload,payload.Length);
         if(size<=0)throw new Exception("Encode "+size);
         bytes+=size;
         encoded[src]=size;
         wire[0]=(byte)src;wire[1]=(byte)n;wire[2]=(byte)(n>>8);wire[3]=11;
         Buffer.BlockCopy(payload,0,wire,4,size);
         for(int dst=0;dst<8;dst++)if(src!=dst)sockets[src].SendTo(wire,size+4,SocketFlags.None,addresses[dst]);
         if(offset<Frames)for(int k=0;k<frame;k++)Add(local,src,offset+k,input[k]);
       }
       for(int dst=0;dst<8;dst++){
         var sock=sockets[dst];int all=255^(1<<dst);
         while(mask[dst]!=all&&sock.Poll(500,SelectMode.SelectRead)){
           int len=sock.ReceiveFrom(wire,ref from);
           int src=wire[0];
           if(len<=4||src>=8||src==dst||wire[3]!=11||(wire[1]+256*wire[2])!=n||
              (mask[dst]&(1<<src))!=0||!addresses[src].Equals(from)||len!=encoded[src]+4)continue;
           Buffer.BlockCopy(wire,4,payload,0,len-4);
           int got=OpusNative.Decode(dec[src,dst],payload,len-4,output,frame,0);
           if(got!=frame)throw new Exception("Decode "+got);
           mask[dst]|=1<<src;received++;
           MixReceived(remote,src,dst,n*frame-look,output);
         }
         for(int src=0;src<8;src++)if(src!=dst&&(mask[dst]&(1<<src))==0){
           lost++;
           if(OpusNative.Decode(dec[src,dst],null,0,output,frame,0)!=frame)throw new Exception("PLC");
           MixReceived(remote,src,dst,n*frame-look,output);
         }
       }
       double end=clock.Elapsed.TotalMilliseconds;
       work[n]=end-begin;
       latencies[n]=end-n*ms+look/48.0;
       if(end>due+ms)late++;
       if(n%Math.Max(1,200/ms)==0)progress(100*n/rounds);
     }
     if(received+lost!=rounds*56L)throw new Exception("Packet count mismatch");
     Array.Sort(latencies);Array.Sort(work);
     double peak=1,aa=0,bb=0,ab=0;
     for(int i=0;i<local.Length;i++){
       peak=Math.Max(peak,Math.Max(Math.Abs(local[i]),Math.Abs(remote[i])));
       aa+=(double)local[i]*local[i];bb+=(double)remote[i]*remote[i];ab+=(double)local[i]*remote[i];
     }
     if(aa<=0||bb<=0)throw new Exception("No audio");
     Source=Wav(local,29000.0/peak);Received=Wav(remote,29000.0/peak);
     Summary=String.Format("8명 · 56경로    수신 {0:N0}    손실 {1}\r\n처리 완료 추정 중앙값 {2:F2} ms    95백분위 {3:F2} ms\r\n주기 초과 {4} / {5}    코덱 선행 지연 {6:F2} ms",received,lost,Percentile(latencies,.5),Percentile(latencies,.95),late,rounds,look/48.0);
     Report=String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:F2},{4},{5},{6},{7},{8:F2},{9:F2},{10:F2},{11:F2},{12:F2},{13:F5}",version,ms,kbps,bytes*8.0/(8*rounds*ms),received,lost,late,rounds,look/48.0,Percentile(work,.5),Percentile(work,.95),Percentile(latencies,.5),Percentile(latencies,.95),ab/Math.Sqrt(aa*bb));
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
