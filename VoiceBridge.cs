using System;
using System.Net;
using System.Net.WebSockets;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

// This endpoint exists only on the loopback desktop server. It is never proxied.
static class VoiceBridge {
 [DllImport("ole32.dll")] static extern int PropVariantClear(ref EndpointValue value);
 static int occupied;
#if TEST
 public static volatile int Strength=20;
#endif
 public static Dictionary<string,string> Inputs(){
   var result=new Dictionary<string,string>();
   var en=(IEndpoints)new EndpointEnumerator();IDeviceList list=null;
   try{
     en.EnumDevices(1,1,out list);
     int count;list.GetCount(out count);
     for(int i=0;i<count;i++){
       IDevice dev=null;IEndpointProperties props=null;
       try{
         list.Item(i,out dev);
         string id;dev.GetId(out id);
         dev.OpenPropertyStore(0,out props);
         var key=new EndpointKey{fmtid=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),pid=14};
         EndpointValue value;props.GetValue(ref key,out value);
         try{result[id]=value.type==31?Marshal.PtrToStringUni(value.text):"Input "+(i+1);}
         finally{PropVariantClear(ref value);}
       }catch(COMException){}
       finally{if(props!=null)Marshal.ReleaseComObject(props);if(dev!=null)Marshal.ReleaseComObject(dev);}
     }
   }finally{if(list!=null)Marshal.ReleaseComObject(list);Marshal.ReleaseComObject(en);}
   return result;
 }
 static void Send(WebSocket ws,byte[] bytes,int length,WebSocketMessageType type){
   var send=ws.SendAsync(new ArraySegment<byte>(bytes,0,length),type,true,CancellationToken.None);
   if(!send.Wait(1500)){ws.Abort();throw new TimeoutException();}
 }
 static void Json(WebSocket ws,object data){
   byte[] bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data));
   Send(ws,bytes,bytes.Length,WebSocketMessageType.Text);
 }
 public static void Handle(HttpListenerContext c){
   if(!c.Request.IsWebSocketRequest){c.Response.StatusCode=400;return;}
   var ws=c.AcceptWebSocketAsync(null).GetAwaiter().GetResult().WebSocket;
   using(ws){
     bool claimed=false;
     try{
       byte[] req=new byte[2048];
       var initial=ws.ReceiveAsync(new ArraySegment<byte>(req),CancellationToken.None);
       if(!initial.Wait(8000))return;
       var first=initial.Result;
       if(first.MessageType!=WebSocketMessageType.Text||!first.EndOfMessage)return;
       string id=Encoding.UTF8.GetString(req,0,first.Count);
       var closed=ws.ReceiveAsync(new ArraySegment<byte>(req),CancellationToken.None);
#if TEST
       if(id=="test"){
         Json(ws,new {rate=48000,period=480,channels=1});
         byte[] block=new byte[480*4];float[] signal=new float[480];
         var time=Stopwatch.StartNew();int n=0;
         while(!closed.IsCompleted&&ws.State==WebSocketState.Open){
           int amplitude=Strength;
           if(amplitude<0)break;
           for(int i=0;i<480;i++)signal[i]=(float)(amplitude*.01*Math.Sin(2*Math.PI*440*(480L*n+i)/48000));
           Buffer.BlockCopy(signal,0,block,0,block.Length);
           Send(ws,block,block.Length,WebSocketMessageType.Binary);
           n++;int delay=n*10-(int)time.ElapsedMilliseconds;
           if(delay>0)Thread.Sleep(delay);
         }
         return;
       }
       Json(ws,new {error="시험 빌드에서 실제 마이크는 사용할 수 없습니다."});
#else
       string label;
       if(!Inputs().TryGetValue(id,out label)){Json(ws,new {error="입력 장치를 다시 선택하세요."});return;}
       if(Interlocked.CompareExchange(ref occupied,1,0)!=0){Json(ws,new {error="다른 창에서 마이크를 사용하고 있습니다."});return;}
       claimed=true;
       if(MessageBox.Show(label+"\r\n\r\n이 마이크의 소리를 이 PC의 Harmonia 연습실에 연결할까요?\r\n다른 참가자에게 보내려면 연습실에서 전송을 켜야 합니다.",
           "Harmonia · Windows 마이크",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2,MessageBoxOptions.DefaultDesktopOnly)!=DialogResult.Yes){
         Json(ws,new {error="Windows 마이크 연결을 취소했습니다."});return;
       }
       if(!closed.IsCompleted)Capture(ws,id,closed);
#endif
     }catch(Exception ex){
       try{if(ws.State==WebSocketState.Open)Json(ws,new {error="Windows 입력 중단 · "+AudioLab.Error(ex)});}catch{}
     }finally{
       if(claimed)Interlocked.Exchange(ref occupied,0);
       try{if(ws.State==WebSocketState.Open||ws.State==WebSocketState.CloseReceived)ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"end",CancellationToken.None).Wait(250);}catch{}
     }
   }
 }
 static unsafe void Capture(WebSocket ws,string id,System.Threading.Tasks.Task closed){
   using(var mic=new Endpoint(true,id)){
     mic.Open(true,5);
     Json(ws,new {rate=mic.Rate,period=mic.Period,channels=mic.Channels});
     byte[] bytes=new byte[mic.Size*4];
     mic.Start();
     while(!closed.IsCompleted&&ws.State==WebSocketState.Open){
       if(!mic.Ready.WaitOne(1000))throw new TimeoutException("장치 응답 없음");
       int frames;mic.Input.GetNextPacketSize(out frames);
       while(frames>0&&!closed.IsCompleted){
         int flags;ulong position,qpc;IntPtr src;
         mic.Input.GetBuffer(out src,out frames,out flags,out position,out qpc);
         try{
           if(frames>mic.Size)throw new InvalidOperationException();
           fixed(byte* ptr=bytes){
             float* dest=(float*)ptr;
             for(int i=0;i<frames;i++){
               float s=0;
               if((flags&2)==0&&src!=IntPtr.Zero){
                 for(int ch=0;ch<mic.Channels;ch++){
                   int k=i*mic.Channels+ch;
                   s+=mic.Floating?((float*)src)[k]:((short*)src)[k]/32768f;
                 }
               }
               dest[i]=s/mic.Channels;
             }
           }
         }finally{mic.Input.ReleaseBuffer(frames);}
         if(frames>0)Send(ws,bytes,frames*4,WebSocketMessageType.Binary);
         mic.Input.GetNextPacketSize(out frames);
       }
     }
   }
 }
}
