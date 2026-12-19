using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Core Audio COM declarations, in vtable order. Unused slots are never called.
[ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
class EndpointEnumerator {}
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEndpoints {
 void EnumDevices(int flow,int state,out IDeviceList devices);
 void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
 void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice device);
}
[ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceList {
 void GetCount(out int count);
 void Item(int i,out IDevice dev);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice {
 void Activate(ref Guid iid,int clsctx,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)]out object client);
 void OpenPropertyStore(int access,out IEndpointProperties props);
 void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
}
[ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEndpointProperties {
 void GetCount();
 void GetAt();
 void GetValue(ref EndpointKey key,out EndpointValue value);
}
[StructLayout(LayoutKind.Sequential)]
struct EndpointKey {public Guid fmtid; public int pid;}
[StructLayout(LayoutKind.Explicit,Size=24)]
struct EndpointValue {
 [FieldOffset(0)]public ushort type;
 [FieldOffset(8)]public IntPtr text;
}
[ComImport,Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient3 {
 void Initialize();
 void GetBufferSize(out int frames);
 void GetStreamLatency(out long ticks);
 void GetCurrentPadding(out int frames);
 void IsFormatSupported();
 void GetMixFormat(out IntPtr format);
 void GetDevicePeriod(out long normal,out long shortest);
 void Start();
 void Stop();
 void Reset();
 void SetEventHandle(IntPtr handle);
 void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object service);
 void IsOffloadCapable();
 void SetClientProperties();
 void GetBufferSizeLimits();
 void GetSharedModeEnginePeriod(IntPtr format,out int normal,out int step,out int min,out int max);
 void GetCurrentSharedModeEnginePeriod(out IntPtr format,out int frames);
 void InitializeSharedAudioStream(int flags,int frames,IntPtr format,IntPtr session);
}
[ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICapture {
 void GetBuffer(out IntPtr data,out int frames,out int flags,out ulong position,out ulong qpc);
 void ReleaseBuffer(int frames);
 void GetNextPacketSize(out int frames);
}
[ComImport,Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IRender {
 void GetBuffer(int frames,out IntPtr data);
 void ReleaseBuffer(int frames,int flags);
}
sealed class Endpoint:IDisposable {
 public IAudioClient3 Client;
 public ICapture Input;
 public IRender Output;
 public AutoResetEvent Ready=new AutoResetEvent(false);
 public int Rate,Channels,Period,Default,Min,Step,Max,Size;
 public bool Floating;
 public double Reported;
 bool started;
 IntPtr format;
 public Endpoint(bool capture,string selected=null){
   IEndpoints en=null;IDevice dev=null;
   try{
     en=(IEndpoints)new EndpointEnumerator();
     if(String.IsNullOrEmpty(selected))en.GetDefaultAudioEndpoint(capture?1:0,1,out dev);
     else en.GetDevice(selected,out dev);
     var id=typeof(IAudioClient3).GUID;object o;
     dev.Activate(ref id,23,IntPtr.Zero,out o);
     Client=(IAudioClient3)o;
     Client.GetMixFormat(out format);
     int tag=(ushort)Marshal.ReadInt16(format),bits=Marshal.ReadInt16(format,14);
     Channels=Marshal.ReadInt16(format,2);Rate=Marshal.ReadInt32(format,4);
     if(tag==65534&&Marshal.ReadInt16(format,16)>=22)tag=Marshal.ReadInt32(format,24);
     Floating=tag==3&&bits==32;
     if((!Floating&&!(tag==1&&bits==16))||Channels<1||Channels>32||Rate<8000||Rate>384000)
       throw new NotSupportedException("기본 장치의 공유 형식을 지원하지 않습니다. 16비트 PCM 또는 32비트 실수가 필요합니다.");
     Client.GetSharedModeEnginePeriod(format,out Default,out Step,out Min,out Max);
   }catch{Dispose();throw;}
   finally{Release(dev);Release(en);}
 }
 static void Release(object item){if(item!=null)Marshal.ReleaseComObject(item);}
 public double Ms(int frames){return 1000.0*frames/Rate;}
 public void Open(bool capture,int targetMs){
   int requested=(int)Math.Ceiling(Rate*targetMs/(1000.0*Step))*Step;
   Period=targetMs==0?Default:Math.Max(Min,Math.Min(Max,requested));
   Client.InitializeSharedAudioStream(0x40000,Period,format,IntPtr.Zero);
   Client.GetBufferSize(out Size);long ticks;
   Client.GetStreamLatency(out ticks);Reported=ticks/10000.0;
   Client.SetEventHandle(Ready.SafeWaitHandle.DangerousGetHandle());
   Guid id=(capture?typeof(ICapture):typeof(IRender)).GUID;
   object service;Client.GetService(ref id,out service);
   if(capture)Input=(ICapture)service;else Output=(IRender)service;
   IntPtr actual;int frames;
   Client.GetCurrentSharedModeEnginePeriod(out actual,out frames);
   Marshal.FreeCoTaskMem(actual);Period=frames;
 }
 public void Start(){Client.Start();started=true;}
 public string Info(){
   return String.Format("{0} Hz · {1}ch · 최소 {2:F2} ms · 기본 {3:F2} ms",Rate,Channels,Ms(Min),Ms(Default));
 }
 public string Active(){
   return String.Format("{0} Hz · 주기 {1:F2} ms · 장치 지연 {2}",Rate,Ms(Period),Reported>0?Reported.ToString("F2")+" ms":"미보고");
 }
 public void Dispose(){
   if(started)try{Client.Stop();}catch(COMException){}
   Release(Input);Release(Output);Release(Client);
   if(format!=IntPtr.Zero)Marshal.FreeCoTaskMem(format);
   Ready.Dispose();
 }
}

// One event thread owns both endpoints and this bounded mono FIFO.
sealed class MonitorQueue {
 readonly float[] pcm;
 readonly double step;
 readonly int limit;
 double cursor;
 long written;
 public int Dropped,Empty;
 public int Count{get{return (int)(written-(long)cursor);}}
 public MonitorQueue(int inputRate,int outputRate,int cap){
   step=(double)inputRate/outputRate;
   limit=cap;pcm=new float[cap+2];
 }
 public void Push(float value){
   if(Count>=limit){cursor+=1;Dropped++;}
   pcm[written++%pcm.Length]=value;
 }
 public float Next(){
   if(Count<2||cursor+step>written){Empty++;return 0;}
   long i=(long)cursor;
   float a=pcm[i%pcm.Length],b=pcm[(i+1)%pcm.Length];
   float v=a+(b-a)*(float)(cursor-i);
   cursor+=step;return v;
 }
}

sealed class AudioLab {
 public volatile int Volume=8;
 public volatile string Status="";
 public volatile int Peak;
 public ManualResetEvent Quit=new ManualResetEvent(false);
 public static string Error(Exception e){
   return e.Message+" (0x"+e.HResult.ToString("X8")+")";
 }
 public static string Devices(){
   string s;
   try{using(var d=new Endpoint(false))s="출력   "+d.Info();}
   catch(Exception e){s="출력   "+Error(e);}
   try{using(var d=new Endpoint(true))s+="\r\n입력   "+d.Info();}
   catch(Exception e){s+="\r\n입력   "+Error(e);}
   return s;
 }
 static void FillSilence(Endpoint d,int n){
   if(n<=0)return;
   IntPtr block;d.Output.GetBuffer(n,out block);d.Output.ReleaseBuffer(n,2);
 }
 public static string Probe(int target){
   using(var d=new Endpoint(false)){
     d.Open(false,target);
     FillSilence(d,d.Size);
     double[] times=new double[120];
     var clock=Stopwatch.StartNew();
     double last=0;int samples=0;
     d.Start();
     while(samples<times.Length&&clock.ElapsedMilliseconds<4000){
       if(!d.Ready.WaitOne(1000))break;
       double current=clock.Elapsed.TotalMilliseconds;
       int padding;d.Client.GetCurrentPadding(out padding);
       int n=d.Size-padding;
       if(n==0)continue;
       FillSilence(d,n);
       if(last>0)times[samples++]=current-last;
       last=current;
     }
     if(samples<30)throw new Exception("출력 이벤트 부족");
     Array.Sort(times,0,samples);
     return d.Active()+"\r\n"+String.Format("출력 이벤트 {0}회 · 간격 중앙값 {1:F2} ms · 95백분위 {2:F2} ms",samples,times[samples/2],times[(int)Math.Ceiling(samples*.95)-1]);
   }
 }
 public static void CheckQueue(){
   foreach(int input in new[]{44100,48000,96000}){
     var q=new MonitorQueue(input,48000,input/10);
     double error=0;
     for(int block=0;block<200;block++){
       for(int k=0;k<input/100;k++)q.Push((float)Math.Sin(2*Math.PI*440*(block*input/100+k)/input));
       if(block==0)continue;
       for(int i=0;i<480;i++)error=Math.Max(error,Math.Abs(q.Next()-Math.Sin(2*Math.PI*440*((block-1)*480+i)/48000)));
     }
     if(error>.001||q.Empty>0||q.Dropped>0)throw new Exception("Resample test failed");
     for(int i=0;i<input;i++)q.Push(.5f);
     if(q.Dropped==0||q.Count>input/10)throw new Exception("FIFO limit");
     for(int i=0;i<6000;i++)q.Next();
     if(q.Empty==0||q.Next()!=0)throw new Exception("Silence test failed");
   }
 }
 public unsafe void Monitor(int target){
   using(var mic=new Endpoint(true))
   using(var output=new Endpoint(false)){
     mic.Open(true,target);output.Open(false,target);
     var q=new MonitorQueue(mic.Rate,output.Rate,Math.Max(mic.Rate/25,4*mic.Period));
     WaitHandle[] events={Quit,mic.Ready,output.Ready};
     var clock=Stopwatch.StartNew();
     string header="입력   "+mic.Active()+"\r\n출력   "+output.Active();
     long last=0;int gaps=0,peak=0,queued=0,outputFrames=0;
     double inputAge=-1;
     FillSilence(output,output.Size);output.Start();mic.Start();
     bool warm=false;
     while(true){
       int evt=WaitHandle.WaitAny(events,1500);
       if(evt==0)break;
       if(evt==WaitHandle.WaitTimeout)throw new Exception("오디오 장치가 응답하지 않습니다.");
       int frames;
       if(evt==1){
         mic.Input.GetNextPacketSize(out frames);
         while(frames>0){
           int flags;ulong pos,qpc;IntPtr p;
           mic.Input.GetBuffer(out p,out frames,out flags,out pos,out qpc);
           try{
             if((flags&1)!=0&&pos>0)gaps++;
             if((flags&4)==0&&qpc>0)
               inputAge=Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency-qpc/10000.0;
             for(int i=0;i<frames;i++){
               float sample=0;
               if((flags&2)==0&&p!=IntPtr.Zero){
                 for(int ch=0;ch<mic.Channels;ch++){
                   int n=i*mic.Channels+ch;
                   sample+=mic.Floating?((float*)p)[n]:((short*)p)[n]/32768f;
                 }
                 sample/=mic.Channels;
               }
               peak=Math.Max(peak,(int)(Math.Abs(sample)*100));q.Push(sample);
             }
           }finally{mic.Input.ReleaseBuffer(frames);}
           mic.Input.GetNextPacketSize(out frames);
         }
       }else{
         int padding;output.Client.GetCurrentPadding(out padding);
         outputFrames=padding;
         int n=output.Size-padding;
         if(n<=0)continue;
         queued=q.Count;
         if(!warm)warm=queued>=(int)Math.Ceiling(n*(double)mic.Rate/output.Rate)+mic.Period;
         if(!warm){FillSilence(output,n);continue;}
         IntPtr ptr;output.Output.GetBuffer(n,out ptr);
         float level=Volume/100f;
         int empty=q.Empty;
         for(int j=0;j<n;j++){
           float s=Math.Max(-.65f,Math.Min(.65f,q.Next()*level));
           for(int ch=0;ch<output.Channels;ch++){
             int k=j*output.Channels+ch;
             float value=ch<2?s:0;
             if(output.Floating)((float*)ptr)[k]=value;else ((short*)ptr)[k]=(short)(value*32767);
           }
         }
         output.Output.ReleaseBuffer(n,0);
         if(q.Empty>empty)warm=false;
       }
       if(clock.ElapsedMilliseconds-last>150){
         last=clock.ElapsedMilliseconds;Peak=Math.Min(100,peak);peak=0;
         Status=header+String.Format("\r\n입력 패킷 경과 {0} · 대기열 {1:F1} ms · 출력 잔량 {2:F1} ms\r\n부족 {3}프레임 · 초과 {4}프레임 · 입력 단절 {5}회",
           inputAge>=0&&inputAge<5000?inputAge.ToString("F1")+" ms":"—",mic.Ms(queued),output.Ms(outputFrames),q.Empty,q.Dropped,gaps);
       }
     }
   }
 }
}

sealed class StudioWindow:Form {
 readonly AudioLab engine=new AudioLab();
 readonly ComboBox period=new ComboBox();
 readonly Button check=new Button(),listen=new Button();
 readonly Label readout=new Label(),volume=new Label();
 readonly ProgressBar meter=new ProgressBar();
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
 Thread worker;
 bool running,closing;
 void Place(Control c,string text,int x,int y,int w,int h){
   c.Text=text;c.SetBounds(x,y,w,h);Controls.Add(c);
   if(c is Button){
     Button b=(Button)c;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
     b.BackColor=Color.FromArgb(65,60,104);b.Cursor=Cursors.Hand;
   }
 }
 public StudioWindow(){
#if OPUSLAB
   Text="Harmonia 0.11  ·  Audio Studio";
#elif LATENCY
   Text="Harmonia 0.10  ·  Audio Studio";
#elif BRIDGE
   Text="Harmonia 0.9  ·  Audio Studio";
#else
   Text="Harmonia 0.8  ·  Audio Studio";
#endif
   Font=new Font("Malgun Gothic",10);AutoScaleMode=AutoScaleMode.Dpi;
   ClientSize=new Size(710,550);StartPosition=FormStartPosition.CenterScreen;
   BackColor=Color.FromArgb(19,20,33);ForeColor=Color.FromArgb(232,230,249);
   FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
   Label title=new Label();title.Font=new Font("Georgia",23,FontStyle.Bold);
   Place(title,"Harmonia",28,22,310,45);
   var studio=new Button();Place(studio,"8인 합창 연습실 열기",434,22,246,46);
   studio.BackColor=Color.FromArgb(119,227,202);studio.ForeColor=BackColor;
   studio.Click+=delegate{
     Process.Start(Application.ExecutablePath,"--studio");
   };
   Place(new Label(),"온라인 합창은 별도 창에서 열립니다. 아래 설정은 이 PC에서 듣는 내 목소리에 적용됩니다.",30,81,655,42);
   Label sub=new Label();sub.Font=new Font("Malgun Gothic",13,FontStyle.Bold);
   Place(sub,"Windows 기본 장치  ·  WASAPI 공유 모드",28,133,640,35);
   period.DropDownStyle=ComboBoxStyle.DropDownList;
   period.Items.AddRange(new string[]{"장치 기본 주기","최소 주기 요청","5 ms 요청","10 ms 요청"});
   period.SelectedIndex=0;
   Place(period,"",30,179,176,36);
   Place(check,"무음 출력 시험",220,175,180,40);
   Place(listen,"내 목소리 듣기 시작",414,175,266,40);
   Place(readout,"기본 장치 조회 중…",30,233,650,97);
   readout.ForeColor=Color.FromArgb(166,230,214);
   Place(meter,"",30,332,648,12);
   Place(volume,"모니터 음량 8%",30,366,174,36);
   var slider=new TrackBar{Minimum=0,Maximum=40,Value=8,TickFrequency=5};
   Place(slider,"",200,360,480,48);
   slider.ValueChanged+=delegate{engine.Volume=slider.Value;volume.Text="모니터 음량 "+slider.Value+"%";};
   Place(new Label(),"마이크는 ‘내 목소리 듣기 시작’을 누를 때만 사용합니다. 유선 헤드폰을 착용하고 연습실의 ‘내 소리 듣기’는 꺼 주세요. 소리가 끊기면 정지 후 장치 기본 주기를 선택하세요.",30,412,650,64);
   Place(new Label(),"장치 보고값과 출력 이벤트 간격은 실제 마이크 → 헤드폰 지연과 다릅니다.",30,490,650,42);
#if OPUSLAB
   ClientSize=new Size(710,610);
   var lab=new Button();
   Place(lab,"8인 합창  ·  Opus 전송 테스트 열기",30,536,650,46);
   lab.Click+=delegate{
     if(running){MessageBox.Show("기존 장치 테스트나 모니터링을 종료한 뒤 열어 주세요.");return;}
     using(var form=new OpusWindow())form.ShowDialog(this);
   };
#endif
   Shown+=delegate{Run(0);};
   check.Click+=delegate{Run(1);};
   listen.Click+=delegate{if(running)engine.Quit.Set();else Run(2);};
   timer.Interval=150;
   timer.Tick+=delegate{meter.Value=engine.Peak;readout.Text=engine.Status;};
   FormClosing+=delegate(object sender,FormClosingEventArgs args){
     if(worker!=null&&worker.IsAlive){args.Cancel=true;closing=true;engine.Quit.Set();}
   };
   FormClosed+=delegate{timer.Dispose();engine.Quit.Dispose();};
 }
 void Run(int op){
   int target=new[]{0,1,5,10}[period.SelectedIndex];
   running=op==2;
   period.Enabled=check.Enabled=false;listen.Enabled=running;
   listen.Text=running?"모니터링 정지":"내 목소리 듣기 시작";
   engine.Status="장치 확인 중…";engine.Quit.Reset();timer.Start();
   worker=new Thread(delegate(){
     string result;
     try{
       if(op==0)result=AudioLab.Devices();
       else if(op==1)result=AudioLab.Probe(target);
       else{engine.Monitor(target);result="모니터링 종료 · "+engine.Status;}
     }catch(Exception e){result="장치 확인 필요 · "+AudioLab.Error(e);}
     BeginInvoke((Action)delegate{
       timer.Stop();readout.Text=result;meter.Value=0;engine.Peak=0;
       listen.Text="내 목소리 듣기 시작";running=false;
       period.Enabled=check.Enabled=listen.Enabled=true;worker=null;
       if(closing)Close();
     });
   });
   worker.IsBackground=true;worker.SetApartmentState(ApartmentState.MTA);worker.Start();
 }
#if TEST
 public void CheckWindow(){
   Opacity=0;ShowInTaskbar=false;
   int stage=0;
   var test=new System.Windows.Forms.Timer{Interval=180};
   test.Tick+=delegate{
     if(worker!=null)return;
     if(stage++==0){check.PerformClick();return;}
     test.Stop();
     Console.WriteLine(readout.Text);
     using(var image=new Bitmap(ClientSize.Width,ClientSize.Height)){
       DrawToBitmap(image,new Rectangle(Point.Empty,ClientSize));
       image.Save("Audio-Preview.png",System.Drawing.Imaging.ImageFormat.Png);
     }
     if(!readout.Text.Contains("95"))Environment.ExitCode=1;
     Close();
   };
   test.Start();Application.Run(this);test.Dispose();
 }
#endif
}
