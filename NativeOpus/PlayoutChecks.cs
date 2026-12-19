public static class PlayoutChecks {
 public static void Run(){
   foreach(int ms in new[]{5,10,20})foreach(int seed in new[]{12012,13001,13002,13003}){
     int rounds=20000/ms+1;
     var q=new Playout(ms,rounds,true,true,seed);
     byte[] wire=new byte[6];
     for(int t=0;t<rounds+Playout.MaxDelayMs/ms;t++){
       wire[4]=(byte)t;wire[5]=(byte)(t>>8);
       if(t<rounds)for(int i=0;i<8;i++)for(int j=0;j<8;j++)if(i!=j)q.Schedule(i,j,t,t,wire,2);
       if(!q.Tick(t))continue;
       for(int pass=0;pass<(q.CatchUp?2:1);pass++){
         if(q.Wait[q.Next]!=(t-q.Next)*ms||q.Wait[q.Next]>40)throw new Exception("Deadline");
         for(int i=0;i<8;i++)for(int j=0;j<8;j++)if(i!=j){
           byte[] data=q.Take(i,j);
           if(data!=null&&data[0]+256*data[1]!=q.Next)throw new Exception("Order");
         }
         q.Next++;
       }
     }
     if(q.Next!=rounds||q.Holds==0||q.Recovered!=q.Holds||q.Wait[rounds-1]!=Math.Max(10,ms)||
        q.Concealed!=q.Dropped+q.Late)throw new Exception("Recovery "+ms+" "+seed);
     Console.WriteLine("PASS {0} ms seed {1}: late {2}, PLC {3}, longest {4} ms, recovered {5} ms",
       ms,seed,q.Late,q.Concealed,q.Longest*ms,q.Recovered*ms);
   }
 }
}
