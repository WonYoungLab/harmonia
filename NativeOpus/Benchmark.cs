using System;
using System.IO;
static class Benchmark {
 public static int Main(){
   string dir="NativeOpus/Results";
   Directory.CreateDirectory(dir);
   string csv=dir+"/measurements.csv";
   File.WriteAllText(csv,"version,frame_ms,target_kbps,payload_kbps,received,lost,overrun_frames,frames,lookahead_ms,work_p50_ms,work_p95_ms,estimated_p50_ms,estimated_p95_ms,waveform_correlation\r\n");
   foreach(int ms in new[]{5,10,20}){
     var trial=new OpusTrial();
     trial.Run(ms,96,delegate{},delegate{return false;});
     Console.WriteLine(trial.Report);
     File.AppendAllText(csv,trial.Report+"\r\n");
     File.WriteAllBytes(dir+"/Original-"+ms+"ms.wav",trial.Source);
     File.WriteAllBytes(dir+"/Opus-"+ms+"ms-96.wav",trial.Received);
   }
   return 0;
 }
}
