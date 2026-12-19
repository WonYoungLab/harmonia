using System;
using System.Collections.Generic;

// Time is quantized to one audio frame. Each path has an independent
// impairment trace, so socket polling order cannot affect the experiment.
sealed class Playout {
 public const int Seed=12012;
 public const int MaxDelayMs=80;
 sealed class Packet {
   public int Path,Sequence,Delay;
   public byte[] Audio;
 }
 sealed class PathState {
   public Random Random;
   public int Burst,Highest=-1,Run;
   public readonly SortedDictionary<int,byte[]> Queue=new SortedDictionary<int,byte[]>();
 }
 readonly PathState[] paths=new PathState[64];
 readonly List<Packet>[] arrivals;
 readonly int[] histogram;
 readonly int ms;
 readonly bool impaired,adaptive;
 int target,observations,quiet;
 public int Recovered;
 public bool CatchUp {get;private set;}
 public int Next,Reordered,Duplicates,Dropped,Late,Concealed,Runs,Longest,Holds;
 public readonly double[] Wait;
 public Playout(int frameMs,int rounds,bool impaired,bool adaptive):this(frameMs,rounds,impaired,adaptive,Seed){}
 public Playout(int frameMs,int rounds,bool impaired,bool adaptive,int seed){
   ms=frameMs;this.impaired=impaired;this.adaptive=adaptive;
   target=Math.Max(1,(adaptive?10:20)/ms);
   Wait=new double[rounds];
   histogram=new int[MaxDelayMs/ms+1];
   arrivals=new List<Packet>[histogram.Length];
   for(int i=0;i<arrivals.Length;i++)arrivals[i]=new List<Packet>();
   for(int i=0;i<64;i++)paths[i]=new PathState{Random=new Random(seed+i)};
 }
 public void Schedule(int src,int dst,int sequence,int tick,byte[] wire,int length){
   int id=src*8+dst;
   var path=paths[id];
   int delay=0;
   bool duplicate=false;
   if(impaired){
     var rng=path.Random;
     int time=sequence*ms;
     int jitter=rng.Next(time>=6000&&time<14000?41:11);
     if(rng.Next(100)<3)jitter+=40;
     delay=(jitter+ms-1)/ms;
     duplicate=rng.Next(100)==0;
     if(path.Burst==0&&rng.Next(500)==0)path.Burst=3;
     if(path.Burst>0){path.Burst--;Dropped++;return;}
   }
   delay=Math.Max(delay,tick-sequence);
   if(delay>MaxDelayMs/ms){Late++;return;}
   var packet=new Packet{Path=id,Sequence=sequence,Delay=delay,Audio=new byte[length]};
   Buffer.BlockCopy(wire,4,packet.Audio,0,length);
   var bucket=arrivals[(sequence+delay)%arrivals.Length];
   bucket.Add(packet);
   if(duplicate)bucket.Add(packet);
 }
 // All paths share a deadline. React to widespread starvation immediately,
 // but require sustained low jitter before overlapping two decoded frames.
 public bool Tick(int tick){
   var bucket=arrivals[tick%arrivals.Length];
   Packet previous=null;
   foreach(var packet in bucket){
     if(previous==packet){Duplicates++;continue;}
     previous=packet;
     histogram[packet.Delay]++;observations++;
     var path=paths[packet.Path];
     int n=packet.Sequence;
     if(path.Queue.ContainsKey(n)){Duplicates++;continue;}
     if(n<path.Highest)Reordered++;
     path.Highest=Math.Max(path.Highest,n);
     if(n<Next){Late++;continue;}
     path.Queue.Add(n,packet.Audio);
   }
   bucket.Clear();
   CatchUp=false;
   if(Next>=Wait.Length)return false;
   int depth=tick-Next;
   if(adaptive){
     int limit=40/ms;
     if((tick+1)%(500/ms)==0&&observations>0){
       int count=0,p95=0;
       for(;p95<histogram.Length;p95++){
         count+=histogram[p95];
         if(count*100>=observations*95)break;
       }
       int wanted=Math.Min(limit,Math.Max(Math.Max(1,10/ms),p95));
       if(wanted>=target){target=wanted;quiet=0;}
       else if(++quiet>=2)target--;
       observations=0;Array.Clear(histogram,0,histogram.Length);
     }
     if(depth>=target&&depth<limit){
       int missing=0;
       for(int id=0;id<64;id++)if(id/8!=id%8&&!paths[id].Queue.ContainsKey(Next))missing++;
       if(missing>=12){target=depth+1;quiet=0;}
     }
     CatchUp=depth>target&&Next+1<Wait.Length;
   }
   if(depth<target){if(Next>0)Holds++;return false;}
   Wait[Next]=depth*ms;
   if(CatchUp){Wait[Next+1]=(depth-1)*ms;Recovered++;}
   return true;
 }
 public byte[] Take(int src,int dst){
   var path=paths[src*8+dst];
   byte[] data;
   if(path.Queue.TryGetValue(Next,out data)){
     path.Queue.Remove(Next);path.Run=0;
     return data;
   }
   Concealed++;
   if(++path.Run==1)Runs++;
   Longest=Math.Max(Longest,path.Run);
   return null;
 }
}
