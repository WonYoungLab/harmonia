using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Linq;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Web.Script.Serialization;

// Only local connections. A shared deployment needs an HTTPS reverse proxy.
class Harmonia {
#if TEST
    static string Local = "http://localhost:38502";
#else
    const string Local = "http://localhost:38501";
#endif
    static string origin = Local;
    static DateTime last = DateTime.UtcNow;
    static bool shared,desktopInput;
    static object sync = new object();
    static Dictionary<string, Room> rooms = new Dictionary<string, Room>();
    static Dictionary<string, byte[]> assets = new Dictionary<string, byte[]>();
    class Request {
        public string token, name, offer, answer;
        public DateTime expires;
    }
    class Room {
        public string secret;
        public DateTime expires;
        public Dictionary<string,Request> pending = new Dictionary<string,Request>();
    }
    static string Token(){return Guid.NewGuid().ToString("N");}
    static object Signal(string path, Dictionary<string,string> p){
        var now=DateTime.UtcNow;
        foreach(var key in rooms.Keys.ToArray())if(rooms[key].expires<now)rooms.Remove(key);
        Func<string,string> get=k=>p.ContainsKey(k)?p[k]??"":"";
        if(path=="create"){
            if(rooms.Count>=100)return new {error="busy"};
            string code;
            do{code=Token().Substring(0,10).ToUpperInvariant();}while(rooms.ContainsKey(code));
            var r=new Room{secret=Token(),expires=now.AddMinutes(3)};
            rooms.Add(code,r);
            return new {code,secret=r.secret};
        }
        Room room;
        if(!rooms.TryGetValue(get("code"),out room))return new {error="expired"};
        var list=room.pending;
        foreach(var id in list.Keys.ToArray())if(list[id].expires<now)list.Remove(id);
        string ticket=get("ticket");
        if(path=="join"){
            if(list.Count>=12)return new {error="busy"};
            if(!get("offer").StartsWith("H7.")||get("offer").Length>80000)return new {error="invalid"};
            ticket=Token();
            var name=get("name");
            list.Add(ticket,new Request{token=ticket,name=name.Substring(0,Math.Min(name.Length,16)),offer=get("offer"),expires=now.AddMinutes(2)});
            return new {ticket};
        }
        Request entry;
        if(path=="wait"){
            if(!list.TryGetValue(ticket,out entry))return new {error="expired"};
            return new {answer=entry.answer};
        }
        if(get("secret")!=room.secret)return new {error="denied"};
        room.expires=now.AddMinutes(3);
        if(path=="list")return new {requests=list.Values.Where(x=>x.answer==null).Select(x=>new {ticket=x.token,name=x.name,offer=x.offer}).ToArray()};
        if(path=="answer"&&list.TryGetValue(ticket,out entry)&&entry.answer==null){
            entry.answer=get("answer");entry.offer="";entry.expires=now.AddSeconds(30);
            return new {ok=true};
        }
        if(path=="close"){rooms.Remove(get("code"));return new {ok=true};}
        return new {error="expired"};
    }
    static void Respond(HttpListenerContext c){
        var req=c.Request;var res=c.Response;
        try{
            if(!IPAddress.IsLoopback(req.RemoteEndPoint.Address)){res.StatusCode=403;return;}
            string path=req.Url.AbsolutePath;
            res.Headers["Cache-Control"]="no-store";
            res.Headers["X-Content-Type-Options"]="nosniff";
            res.Headers["Referrer-Policy"]="no-referrer";
            res.Headers["X-Frame-Options"]="SAMEORIGIN";
            byte[] bytes;
            if(path.StartsWith("/native/")){
                if(!desktopInput||shared||req.Headers["Origin"]!=Local||req.UserHostName!="localhost:"+new Uri(Local).Port){
                    res.StatusCode=403;return;
                }
                if(path=="/native/capture"){VoiceBridge.Handle(c);return;}
#if TEST
                if(path=="/native/level"&&req.HttpMethod=="POST"){
                    VoiceBridge.Strength=Int32.Parse(req.QueryString["value"]);
                    res.StatusCode=204;return;
                }
#endif
                if(path!="/native/inputs"||req.HttpMethod!="POST"){res.StatusCode=404;return;}
#if TEST
                var devices=new Dictionary<string,string>{{"test","Test signal"}};
#else
                var devices=VoiceBridge.Inputs();
#endif
                bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(devices));
                res.ContentType="application/json";res.ContentLength64=bytes.Length;
                res.OutputStream.Write(bytes,0,bytes.Length);return;
            }
#if TEST
            if(path=="/result"&&req.Headers["Origin"]==Local){
                Console.WriteLine(req.QueryString[0]);Console.Out.Flush();Environment.Exit(0);
            }
#endif
            if(path.StartsWith("/room/")){
                var caller=req.Headers["Origin"];
                bool desktop=shared && caller=="http://localhost:38501";
#if TEST
                desktop=shared && caller=="http://localhost:38502";
#endif
                if(!desktop&&caller!=origin){res.StatusCode=403;return;}
                if(desktop){
                    res.Headers["Access-Control-Allow-Origin"]=caller;
                    res.Headers["Vary"]="Origin";
                    res.Headers["Access-Control-Allow-Methods"]="POST";
                    res.Headers["Access-Control-Allow-Headers"]="Content-Type";
                    if(req.HttpMethod=="OPTIONS"){res.StatusCode=204;return;}
                }
                if(req.HttpMethod!="POST"||req.ContentType!="application/json"||req.ContentLength64<0||req.ContentLength64>90000){res.StatusCode=403;return;}
                var js=new JavaScriptSerializer();
                var data=js.Deserialize<Dictionary<string,string>>(new StreamReader(req.InputStream,Encoding.UTF8).ReadToEnd());
                string action=path.Substring(6);
                if(data==null){res.StatusCode=400;return;}
                lock(sync){
                    last=DateTime.UtcNow;
                    object reply=action=="ping"?(object)new {version=7,shared=shared}:Signal(action,data);
                    bytes=Encoding.UTF8.GetBytes(js.Serialize(reply));
                }
                res.ContentType="application/json";
            }else if(req.HttpMethod=="GET"&&assets.TryGetValue(path,out bytes)){
                if(path=="/")lock(sync)last=DateTime.UtcNow;
                res.ContentType=path.EndsWith(".wav")?"audio/wav":path.EndsWith(".md")?"text/plain; charset=utf-8":"text/html; charset=utf-8";
            }else{res.StatusCode=404;return;}
            res.ContentLength64=bytes.Length;
            res.OutputStream.Write(bytes,0,bytes.Length);
        }catch(Exception){try{res.StatusCode=400;}catch{}}
        finally{try{res.Close();}catch{}}
    }
    static void Asset(string path,string name){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var ms=new MemoryStream()){stream.CopyTo(ms);assets[path]=ms.ToArray();}
    }
    static void Open(){
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData})
        foreach(string app in new[]{@"Google\Chrome\Application\chrome.exe",@"Microsoft\Edge\Application\msedge.exe"}){
            string path=Path.Combine(Environment.GetFolderPath(folder),app);
            if(File.Exists(path)){Process.Start(path,"--app="+Local+"/");return;}
        }
        Process.Start(Local+"/");
    }
    [STAThread]
    static int Main(string[] args){
        try{
            if(args.Length==0){
                Application.EnableVisualStyles();
                Application.Run(new StudioWindow());
                return 0;
            }
#if TEST
            if(args.Contains("--window")){
                Application.EnableVisualStyles();
                new StudioWindow().CheckWindow();
                return Environment.ExitCode;
            }
            if(args.Contains("--devices")){
                int code=0;
                var test=new Thread(delegate(){
                    try{
                        AudioLab.CheckQueue();Console.WriteLine("PASS resampling, overflow and silence");
                        Console.WriteLine(AudioLab.Devices());
                        foreach(int ms in new[]{0,1,5,10}){
                            try{Console.WriteLine("Target "+ms+" ms: "+AudioLab.Probe(ms));}
                            catch(Exception e){Console.WriteLine(AudioLab.Error(e));code=2;}
                        }
                    }catch(Exception e){Console.WriteLine(e);code=1;}
                });
                test.SetApartmentState(ApartmentState.MTA);test.Start();test.Join();return code;
            }
            if(args.Contains("--second")){
                Local="http://localhost:38503";origin=Local;shared=true;
            }
#endif
            if(args.Length==2&&args[0]=="--origin"){
                Uri url=new Uri(args[1]);
                if(url.Scheme!="https"||url.GetLeftPart(UriPartial.Authority)!=args[1])return 2;
                origin=args[1];shared=true;
            }
            desktopInput=args.Contains("--studio")&&!shared;
#if TEST
            desktopInput=!shared;
            if(args.Contains("--inputs")){Console.WriteLine("Active WASAPI input count: "+VoiceBridge.Inputs().Count);return 0;}
#endif
            bool service=shared||args.Contains("--serve");
            using(var mutex=new Mutex(false,@"Local\HarmoniaStage10"+new Uri(Local).Port)){
                if(!mutex.WaitOne(0)){if(!service)Open();return 3;}
                Asset("/","app");
#if OPUSLAB
                string page=Encoding.UTF8.GetString(assets["/"]);
                string check=Encoding.UTF8.GetString(OpusNative.Read("choircheck"));
                assets["/"]=Encoding.UTF8.GetBytes(page.Replace("</html>",check+"\n</html>"));
#endif
                Asset("/RealChoir/Stage/Ay-Linda-Amiga.wav","song");Asset("/RealChoir/CREDITS.md","credit");
#if TEST
                Asset("/test","test");assets["/app"]=assets["/"];
#endif
                using(var web=new HttpListener()){
                    web.Prefixes.Add(Local+"/");web.Start();
                    if(!service)Open();
                    while(true){
                        var pending=web.BeginGetContext(null,null);
                        while(!pending.AsyncWaitHandle.WaitOne(10000)){
                            lock(sync)if(!service&&(DateTime.UtcNow-last).TotalMinutes>3)return 0;
                        }
                        var c=web.EndGetContext(pending);
                        pending.AsyncWaitHandle.Close();
                        ThreadPool.QueueUserWorkItem(delegate{Respond(c);});
                    }
                }
            }
        }catch(Exception ex){
            if(args.Length==0||args.Contains("--studio"))MessageBox.Show(ex.Message,"Harmonia");
            return 1;
        }
    }
}
