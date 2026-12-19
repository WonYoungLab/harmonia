param([string]$Folder=(Join-Path $env:TEMP 'Harmonia-Multivox-17058101'))
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;
using System.IO;
public static class ChoirExcerpt {
 public static void Build(string folder,string output){
   using(var ms=new MemoryStream())
   using(var writer=new BinaryWriter(ms)){
     foreach(int id in new[]{1,4,5,8,10,12,15,16}){
       var raw=File.ReadAllBytes(Path.Combine(folder,"s"+id+".wav"));
       int pos=12, size=0, rate=0;
       while(pos+8<=raw.Length){
         var name=System.Text.Encoding.ASCII.GetString(raw,pos,4);
         size=BitConverter.ToInt32(raw,pos+4);pos+=8;
         if(size<0||size>raw.Length-pos)throw new InvalidDataException();
         if(name=="fmt "){
           if(BitConverter.ToInt16(raw,pos)!=1||BitConverter.ToInt16(raw,pos+2)!=1||BitConverter.ToInt16(raw,pos+14)!=16)throw new InvalidDataException();
           rate=BitConverter.ToInt32(raw,pos+4);
         }
         if(name=="data")break;
         pos+=size+(size&1);
       }
       if(rate!=44100||size<rate*2*23)throw new InvalidDataException();
       int length=20*48000;
       var pcm=new double[length];double power=0,peak=0;
       for(int i=0;i<length;i++){
         double index=rate*(2+i/48000.0);
         int j=(int)index;
         double a=BitConverter.ToInt16(raw,pos+2*j),b=BitConverter.ToInt16(raw,pos+2*j+2);
         pcm[i]=(a+(b-a)*(index-j))*Math.Min(1,Math.Min(i,length-i-1)/4800.0);
         power+=pcm[i]*pcm[i];peak=Math.Max(peak,Math.Abs(pcm[i]));
       }
       if(peak<1)throw new InvalidDataException();
       double gain=Math.Min(29000/peak,3100/Math.Sqrt(power/length));
       foreach(double sample in pcm)writer.Write((short)Math.Round(gain*sample));
     }
     File.WriteAllBytes(output,ms.ToArray());
   }
 }
}
'@
[ChoirExcerpt]::Build($Folder,(Join-Path $PSScriptRoot 'Choir.pcm'))
