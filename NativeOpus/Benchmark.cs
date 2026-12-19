using System;
using System.IO;
static class Benchmark {
 public static int Main(){
   string dir="NativeOpus/Results-0.13";
   Directory.CreateDirectory(dir);
   string csv=dir+"/measurements.csv";
   File.WriteAllText(csv,"version,frame_ms,target_kbps,payload_kbps,received,udp_lost,overrun_ticks,ticks,lookahead_ms,work_p50_ms,work_p95_ms,estimated_p50_ms,estimated_p95_ms,waveform_correlation,scenario,buffer,seed,dropped,reordered,duplicates,late,plc_frames,plc_runs,longest_plc_ms,wait_p50_ms,wait_p95_ms,hold_ms,recovered_ms,final_wait_ms\r\n");
   Playout reference=null;
   foreach(int ms in new[]{10,5,20})
   foreach(bool mixed in new[]{false,true})
   foreach(bool adaptive in new[]{false,true}){
     if(ms!=10&&(mixed||adaptive))continue;
     var trial=new OpusTrial();
     trial.Run(ms,96,delegate{},delegate{return false;},mixed,adaptive);
     Console.WriteLine(trial.Report);
     var b=trial.BufferState;
     if(!mixed&&b.Concealed!=0)throw new Exception("Clean path loss");
     if(mixed&&(b.Dropped==0||b.Reordered==0||b.Duplicates==0||b.Longest<3))throw new Exception("Missing impairment");
     if(!adaptive)reference=b;
     else if(reference.Dropped!=b.Dropped||reference.Reordered!=b.Reordered||reference.Duplicates!=b.Duplicates||
       (mixed&&b.Late>=reference.Late))throw new Exception("Trace or deadline regression");
     if(mixed&&adaptive&&(b.Recovered==0||b.Wait[b.Next-1]!=10||b.Longest>=21||b.Late>=5185))
       throw new Exception("v0.12 recovery regression");
     File.AppendAllText(csv,trial.Report+"\r\n");
     string tag=ms+"ms-"+(mixed?"mixed":"clean")+"-"+(adaptive?"adaptive":"fixed");
     File.WriteAllBytes(dir+"/Original-"+tag+".wav",trial.Source);
     if(mixed&&adaptive)File.WriteAllBytes(dir+"/Timeline-"+tag+".wav",trial.Timeline);
     File.WriteAllBytes(dir+"/Opus-"+tag+".wav",trial.Received);
   }
   return 0;
 }
}
