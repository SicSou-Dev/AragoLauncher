using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Diagnostics;

namespace Aragonite {
    // The local Discord RPC pipe needs neither a Discord password nor a bot token.
    internal sealed class DiscordPresence : IDisposable {
        readonly string appId,asset;readonly Action<string> status;
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        readonly object gate=new object();
        readonly Thread thread;
        volatile bool stopped;
        bool enabled;
        string details="Dans le launcher",state="Prêt à jouer";
        long start=Now();
        static long Now(){return (long)(DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;}
        internal DiscordPresence(string id,string logo,bool on,Action<string> notify){
            appId=id??"";asset=String.IsNullOrWhiteSpace(logo)?"aragonite":logo;enabled=on;status=notify;
            if(Configured){thread=new Thread(Worker){IsBackground=true,Name="Aragonite Discord"};thread.Start();}
            else status("Application Discord à configurer");
        }
        internal bool Configured{get{return Regex.IsMatch(appId,@"^[0-9]{17,22}$");}}
        internal void Enable(bool value){lock(gate){enabled=value;}wake.Set();}
        internal void Update(string d,string s){lock(gate){if(details==d && state==s)return;details=d;state=s;start=Now();}wake.Set();}
        static void Send(Stream pipe,int opcode,object data){
            var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data));
            byte[] head=new byte[8];Buffer.BlockCopy(BitConverter.GetBytes(opcode),0,head,0,4);Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length),0,head,4,4);
            pipe.Write(head,0,head.Length);pipe.Write(bytes,0,bytes.Length);pipe.Flush();
        }
        static byte[] Read(Stream pipe,int size){
            byte[] buffer=new byte[size];int at=0;
            while(at<size){var task=pipe.ReadAsync(buffer,at,size-at);if(!task.Wait(2500))throw new IOException("Discord ne répond pas.");int n=task.Result;if(n==0)throw new EndOfStreamException();at+=n;}
            return buffer;
        }
        static Dictionary<string,object> Receive(Stream pipe) {
            for(int i=0;i<8;i++){
                var h=Read(pipe,8);int op=BitConverter.ToInt32(h,0),n=BitConverter.ToInt32(h,4);
                if(n<0||n>1024*1024)throw new IOException("Trame Discord invalide.");
                string body=Encoding.UTF8.GetString(Read(pipe,n));
                var obj=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(body);
                if(op==3){Send(pipe,4,obj);continue;}
                if(op!=1)throw new IOException("Discord a fermé la session.");
                object evt;if(obj.TryGetValue("evt",out evt)&&Convert.ToString(evt)=="ERROR")throw new IOException("Activité refusée par Discord.");
                return obj;
            }
            throw new IOException("Réponse Discord invalide.");
        }
        static object Command(object activity){return new {cmd="SET_ACTIVITY",args=new {pid=Process.GetCurrentProcess().Id,activity=activity},nonce=Guid.NewGuid().ToString("N")};}
        static object Activity(string d,string s,long timestamp,string logo){return new {details=d,state=s,timestamps=new {start=timestamp},assets=new {large_image=logo,large_text="AragoLauncher"},instance=false};}
        NamedPipeClientStream Connect(){
            for(int i=0;i<10&&!stopped;i++){
                var pipe=new NamedPipeClientStream(".","discord-ipc-"+i,PipeDirection.InOut,PipeOptions.Asynchronous);
                try{pipe.Connect(120);Send(pipe,0,new {v=1,client_id=appId});var ready=Receive(pipe);object evt;if(!ready.TryGetValue("evt",out evt)||Convert.ToString(evt)!="READY")throw new IOException("Discord non prêt.");return pipe;}catch{pipe.Dispose();}
            }return null;
        }
        void Worker(){
            NamedPipeClientStream pipe=null;string last=null;bool published=false;DateTime lastSent=DateTime.MinValue;
            try{
                while(!stopped){
                    bool on;string d,s;long t;lock(gate){on=enabled;d=details;s=state;t=start;}
                    try{
                        if(!on){if(pipe!=null){try{if(published)Send(pipe,1,Command(null));}finally{pipe.Dispose();pipe=null;published=false;last=null;}}status("Partage Discord désactivé");}
                        else{
                            if(pipe==null){pipe=Connect();last=null;}
                            if(pipe==null)status("Discord non détecté sur ce PC");
                            else{
                                string key=d+"\n"+s+"\n"+t;
                                if(key!=last || DateTime.UtcNow-lastSent>TimeSpan.FromSeconds(30)){Send(pipe,1,Command(Activity(d,s,t,asset)));Receive(pipe);last=key;lastSent=DateTime.UtcNow;published=true;status("Activité Discord partagée");}
                            }
                        }
                    }catch{if(pipe!=null)pipe.Dispose();pipe=null;last=null;published=false;status("Discord indisponible — nouvelle tentative");}
                    wake.WaitOne(pipe==null?5000:1500);
                }
            }finally{if(pipe!=null){try{if(published)Send(pipe,1,Command(null));}catch{}pipe.Dispose();}}
        }
        public void Dispose(){stopped=true;wake.Set();if(thread!=null)thread.Join(180);if(thread==null||!thread.IsAlive)wake.Dispose();}
        internal static void RunTests(){
            using(var m=new MemoryStream()){Send(m,1,Command(Activity("Minecraft lancé","play.aragonite.fr",123,"aragonite")));m.Position=0;var data=Receive(m);if(Convert.ToString(data["cmd"])!="SET_ACTIVITY")throw new Exception("Test Discord échoué.");var args=(Dictionary<string,object>)data["args"];var activity=(Dictionary<string,object>)args["activity"];if(Convert.ToString(activity["state"])!="play.aragonite.fr")throw new Exception("État Discord invalide.");}
        }
    }
}

