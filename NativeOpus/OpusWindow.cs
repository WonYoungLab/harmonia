using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Media;
using System.Text;
using System.Windows.Forms;

sealed class OpusWindow : Form {
 readonly ComboBox scenario=new ComboBox(),buffer=new ComboBox();
 readonly ComboBox frame=new ComboBox(),rate=new ComboBox();
 readonly Button run=new Button(),original=new Button(),received=new Button(),save=new Button();
 readonly Label status=new Label();
 readonly ProgressBar progress=new ProgressBar();
 readonly SoundPlayer player=new SoundPlayer();
 readonly BackgroundWorker worker=new BackgroundWorker{WorkerSupportsCancellation=true,WorkerReportsProgress=true};
 OpusTrial result;
 bool closing;
 string name;

 void Put(Control c,string title,int x,int y,int w,int h){
   c.SetBounds(x,y,w,h);
   c.Text=title;
   if(c is Button){
     ((Button)c).FlatStyle=FlatStyle.Flat;
     ((Button)c).FlatAppearance.BorderSize=0;
     c.BackColor=Color.FromArgb(64,59,101);
   }
   Controls.Add(c);
 }
 void State(bool busy){
   scenario.Enabled=buffer.Enabled=frame.Enabled=rate.Enabled=!busy;
   original.Enabled=received.Enabled=save.Enabled=!busy&&result!=null;
   run.Text=busy?"측정 취소":"20초 측정 시작";
 }
 void Stop(){
   player.Stop();
   var stream=player.Stream;
   player.Stream=null;
   if(stream!=null)stream.Dispose();
 }
 void Play(byte[] data){
   try{Stop();player.Stream=new MemoryStream(data);player.Load();player.Play();}
   catch(Exception ex){MessageBox.Show(this,ex.Message);}
 }
 public OpusWindow(){
   Text="Harmonia 0.13  ·  Opus";
   Font=new Font("Malgun Gothic",10);
   AutoScaleMode=AutoScaleMode.Dpi;
   StartPosition=FormStartPosition.CenterParent;
   FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
   ClientSize=new Size(650,530);
   BackColor=Color.FromArgb(19,20,33);ForeColor=Color.FromArgb(232,230,249);
   Put(new Label{Font=new Font("Malgun Gothic",16,FontStyle.Bold)},"8인 합창 전송 테스트",24,20,600,42);
   Put(new Label(),"실제 가창 녹음 8개를 이 PC 안에서만 UDP로 주고받습니다.\r\n온라인 연습실은 WebRTC를 사용하며 아래 설정은 테스트에만 적용됩니다.",26,71,600,55);
   Put(frame,"",26,140,154,35);Put(rate,"",192,140,165,35);
   frame.DropDownStyle=rate.DropDownStyle=ComboBoxStyle.DropDownList;
   frame.Items.AddRange(new[]{"5 ms","10 ms","20 ms"});
   rate.Items.AddRange(new[]{"64 kbps / 인","96 kbps / 인"});
   frame.SelectedIndex=rate.SelectedIndex=1;
   Put(run,"",372,134,250,43);
   run.BackColor=Color.FromArgb(119,227,202);run.ForeColor=BackColor;
   Put(scenario,"",26,190,331,35);Put(buffer,"",372,190,250,35);
   scenario.DropDownStyle=buffer.DropDownStyle=ComboBoxStyle.DropDownList;
   scenario.Items.AddRange(new[]{"루프백 · 변동 없음","모의 지연 · 재정렬 · 연속 손실"});
   buffer.Items.AddRange(new[]{"고정 버퍼 · 20 ms","적응형 버퍼 · 최대 40 ms"});
   scenario.SelectedIndex=0;buffer.SelectedIndex=1;
   Put(progress,"",26,239,596,9);
   Put(status,"Ay linda amiga  ·  48 kHz\r\n측정이 끝나면 원음과 수신음을 비교할 수 있습니다.",26,263,596,102);
   status.ForeColor=Color.FromArgb(166,230,214);
   Put(original,"원음 듣기",26,373,132,43);Put(received,"수신음 듣기",169,373,144,43);
   var stop=new Button();Put(stop,"정지",324,373,100,43);Put(save,"수신 WAV 저장",435,373,187,43);
   Put(new Label(),"로컬 추정치는 장치·인터넷 지연을 제외합니다. 수신음에는 대기 변화가 반영됩니다.",26,435,600,30);
   var credit=new Button();Put(credit,"음원 출처 및 라이선스",26,468,225,36);
   credit.Click+=delegate{
     using(var f=new Form{Text="Credits",Size=new Size(700,490),StartPosition=FormStartPosition.CenterParent}){
       var body=Encoding.UTF8.GetString(OpusNative.Read("choircredit"))+"\n\n"+Encoding.UTF8.GetString(OpusNative.Read("opuslicense"));
       f.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Text=body.Replace("\r","").Replace("\n","\r\n")});
       f.ShowDialog(this);
     }
   };
   run.Click+=delegate{
     if(worker.IsBusy){worker.CancelAsync();return;}
     Stop();result=null;State(true);progress.Value=0;
     int ms=new[]{5,10,20}[frame.SelectedIndex],kbps=rate.SelectedIndex==0?64:96;
     name="Opus-"+ms+"ms-"+kbps+(scenario.SelectedIndex==1?"-mixed":"-clean")+(buffer.SelectedIndex==1?"-adaptive":"-fixed");
     status.Text="측정 중…";
     worker.RunWorkerAsync(new[]{ms,kbps,scenario.SelectedIndex,buffer.SelectedIndex});
   };
   worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
     var trial=new OpusTrial();var settings=(int[])e.Argument;
     try{
       trial.Run(settings[0],settings[1],worker.ReportProgress,()=>worker.CancellationPending,settings[2]==1,settings[3]==1);
       e.Result=trial;
     }catch(OperationCanceledException){e.Cancel=true;}
   };
   worker.ProgressChanged+=delegate(object sender,ProgressChangedEventArgs e){progress.Value=e.ProgressPercentage;};
   worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
     if(closing){Close();return;}
     if(e.Cancelled)status.Text="측정을 취소했습니다.";
     else if(e.Error!=null)status.Text=e.Error.Message;
     else{result=(OpusTrial)e.Result;status.Text=result.Summary;}
     State(false);
   };
   original.Click+=delegate{Play(result.Source);};
   received.Click+=delegate{Play(result.Timeline);};
   stop.Click+=delegate{Stop();};
   save.Click+=delegate{
     using(var dialog=new SaveFileDialog{FileName=name+".wav",Filter="Wave|*.wav"}){
       if(dialog.ShowDialog(this)==DialogResult.OK){
         try{File.WriteAllBytes(dialog.FileName,result.Timeline);}
         catch(Exception ex){MessageBox.Show(this,ex.Message);}
       }
     }
   };
   FormClosing+=delegate(object sender,FormClosingEventArgs e){
     if(worker.IsBusy){closing=true;worker.CancelAsync();e.Cancel=true;}
     else{Stop();player.Dispose();worker.Dispose();}
   };
   State(false);
 }
}
