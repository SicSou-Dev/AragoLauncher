using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Aragonite {
    internal sealed class PreparedMinecraft {
        internal string Root, Java, VersionId, MainClass, NativeDirectory, LoggingArgument;
        internal List<string> Classpath;
        internal Dictionary<string,object> Vanilla, Loader;
    }

    // Native launcher. Downloads official metadata and files and invokes the
    // original NeoForge installer headlessly; Minecraft is started by Java.
    internal static class NativeMinecraft {
        const string Manifest = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        const string Neo = "https://maven.neoforged.net/releases/net/neoforged/neoforge/";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024, RecursionLimit = 128 }; }
        internal static Dictionary<string,object> Object(object value) { return value as Dictionary<string,object> ?? new Dictionary<string,object>(); }
        internal static object Get(Dictionary<string,object> value, string key) { object v; return value != null && value.TryGetValue(key, out v) ? v : null; }
        internal static string StringValue(Dictionary<string,object> value, string key) { return Convert.ToString(Get(value,key), CultureInfo.InvariantCulture); }
        static Dictionary<string,object> Child(Dictionary<string,object> value, string key) { return Object(Get(value,key)); }
        static IEnumerable<object> Array(object value) { var list = value as IEnumerable; if (list == null || value is string || value is IDictionary) yield break; foreach (var item in list) yield return item; }
        static long Number(Dictionary<string,object> value, string key) { object result = Get(value,key); return result == null ? -1 : Convert.ToInt64(result,CultureInfo.InvariantCulture); }
        static Dictionary<string,object> ReadJson(string path) { return Object(Serializer().DeserializeObject(File.ReadAllText(path))); }
        static string ReadWeb(string url) { using (var response = Request(url)) using (var reader = new StreamReader(response.GetResponseStream())) return reader.ReadToEnd(); }
        static HttpWebResponse Request(string url) {
            Uri uri;
            if (!Uri.TryCreate(url,UriKind.Absolute,out uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0) throw new IOException("URL de téléchargement invalide.");
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent = "AragoniteLauncher/0.6.0"; request.Timeout = 35000; request.ReadWriteTimeout = 45000; request.MaximumAutomaticRedirections = 8;
            var response = (HttpWebResponse)request.GetResponse();
            if (response.ResponseUri.Scheme != "https") { response.Close(); throw new IOException("Redirection non sécurisée."); }
            return response;
        }
        static string SafePath(string root, string relative) {
            if (String.IsNullOrEmpty(relative) || relative.Contains("\\") || relative.Contains(":")) throw new IOException("Chemin de jeu invalide.");
            var parts = relative.Split('/');
            if (parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.EndsWith(".") || p.EndsWith(" ") || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(p,@"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)",RegexOptions.IgnoreCase))) throw new IOException("Chemin de jeu interdit.");
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(fullRoot,String.Join(Path.DirectorySeparatorChar.ToString(),parts)));
            if (!full.StartsWith(fullRoot,StringComparison.OrdinalIgnoreCase)) throw new IOException("Chemin de jeu hors instance.");
            string current = fullRoot.TrimEnd(Path.DirectorySeparatorChar);
            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("Instance redirigée.");
            foreach (var part in parts) { current = Path.Combine(current,part); if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("Lien de fichier non autorisé."); }
            return full;
        }
        static string Digest(string file, string expected) {
            using (var hash = expected.Length == 64 ? (HashAlgorithm)SHA256.Create() : SHA1.Create())
            using (var stream = File.OpenRead(file)) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static bool Verified(string file, string hash, long size) {
            return File.Exists(file) && (size < 0 || new FileInfo(file).Length == size) && String.Equals(Digest(file,hash),hash,StringComparison.OrdinalIgnoreCase);
        }
        static void Download(string url,string target,string hash,long size) {
            if (!Regex.IsMatch(hash ?? "",@"^(?:[a-fA-F0-9]{40}|[a-fA-F0-9]{64})$") || size > 1024L*1024*1024) throw new IOException("Empreinte de fichier invalide.");
            if (Verified(target,hash,size)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            for (int attempt = 0; ; attempt++) {
                string tmp = target + "." + Guid.NewGuid().ToString("N") + ".part";
                try {
                    using (var res = Request(url)) using (var input = res.GetResponseStream()) using (var output = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)) {
                        long total = 0; byte[] buffer = new byte[65536]; int len;
                        while ((len = input.Read(buffer,0,buffer.Length)) > 0) { total += len; if (total > (size >= 0 ? size : 1024L*1024*1024)) throw new IOException("Taille de fichier non conforme."); output.Write(buffer,0,len); }
                    }
                    if (!Verified(tmp,hash,size)) throw new IOException("Intégrité du téléchargement invalide : " + Path.GetFileName(target));
                    if (File.Exists(target)) File.Replace(tmp,target,null); else File.Move(tmp,target);
                    return;
                } catch (WebException) { if (attempt >= 1) throw; Thread.Sleep(500); }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
        }
        static void DownloadSpec(Dictionary<string,object> spec,string path) {
            Download(StringValue(spec,"url"),path,StringValue(spec,"sha1"),Number(spec,"size"));
        }
        static void WriteText(string path,string content) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(tmp,content,Utf8); if (File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        internal static bool IsPrepared(string root, Configuration config) {
            try { return File.Exists(SafePath(root,"versions/neoforge-"+config.minecraft.loaderVersion+"/neoforge-"+config.minecraft.loaderVersion+".json")); } catch { return false; }
        }
        internal static PreparedMinecraft Prepare(string root,string java,Configuration config,Action<string,double?> progress,Action<string> log) {
            GameBridge.Validate(config); Directory.CreateDirectory(root);
            string mc = config.minecraft.version, neo = config.minecraft.loaderVersion, id = "neoforge-" + neo;
            progress("Vérification de Minecraft " + mc,null);
            var manifest = Object(Serializer().DeserializeObject(ReadWeb(Manifest)));
            var version = Array(Get(manifest,"versions")).Select(Object).FirstOrDefault(v => StringValue(v,"id") == mc);
            if (version == null) throw new IOException("Version Minecraft absente du manifeste officiel.");
            string versionFile = SafePath(root,"versions/"+mc+"/"+mc+".json");
            Download(StringValue(version,"url"),versionFile,StringValue(version,"sha1"),-1);
            var vanilla = ReadJson(versionFile);
            if (StringValue(vanilla,"id") != mc) throw new IOException("Métadonnées Minecraft incorrectes.");
            progress("Téléchargement du client Minecraft",null);
            var client = Child(Child(vanilla,"downloads"),"client");
            string clientPath = SafePath(root,"versions/"+mc+"/"+mc+".jar");
            DownloadSpec(client,clientPath);
            string loaderFile = SafePath(root,"versions/"+id+"/"+id+".json");
            if (!File.Exists(loaderFile)) InstallNeoForge(root,java,neo,loaderFile,progress,log);
            var loader = ReadJson(loaderFile);
            ValidateLoader(loader,mc,id);
            var libraries = MergeLibraries(vanilla,loader);
            progress("Vérification des bibliothèques Minecraft",null);
            string nativeDir = SafePath(root,"natives/"+id);
            Directory.CreateDirectory(nativeDir);
            List<string> classpath;
            try { classpath = PrepareLibraries(root,nativeDir,libraries,progress); }
            catch(IOException) {
                log("Réparation du profil NeoForge et des bibliothèques nécessaires.");
                InstallNeoForge(root,java,neo,loaderFile,progress,log);
                loader=ReadJson(loaderFile); ValidateLoader(loader,mc,id);
                classpath=PrepareLibraries(root,nativeDir,MergeLibraries(vanilla,loader),progress);
            }
            classpath.Add(clientPath);
            progress("Vérification des ressources du jeu",null);
            var assets = Child(vanilla,"assetIndex");
            string indexId = StringValue(assets,"id");
            string indexFile = SafePath(root,"assets/indexes/"+indexId+".json");
            DownloadSpec(assets,indexFile);
            var objects = Child(ReadJson(indexFile),"objects").Values.Select(Object)
                .GroupBy(o => StringValue(o,"hash"),StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            int done = 0, last = -1; object gate = new object();
            Parallel.ForEach(objects,new ParallelOptions { MaxDegreeOfParallelism = 8 }, item => {
                string hash = StringValue(item,"hash");
                if (!Regex.IsMatch(hash,@"^[a-f0-9]{40}$")) throw new IOException("Ressource invalide.");
                Download("https://resources.download.minecraft.net/"+hash.Substring(0,2)+"/"+hash,SafePath(root,"assets/objects/"+hash.Substring(0,2)+"/"+hash),hash,Number(item,"size"));
                lock(gate) { done++; int current = (int)(100L*done/Math.Max(1,objects.Count)); if (current != last) { last=current; progress("Ressources Minecraft : "+done+" / "+objects.Count,current); } }
            });
            string logging = null;
            var loggingClient = Child(Child(vanilla,"logging"),"client");
            var loggingFile = Child(loggingClient,"file");
            if (loggingFile.Count > 0) {
                string path = SafePath(root,"assets/log_configs/"+StringValue(loggingFile,"id"));
                DownloadSpec(loggingFile,path); logging = StringValue(loggingClient,"argument").Replace("${path}",path);
            }
            return new PreparedMinecraft { Root=root,Java=java,VersionId=id,MainClass=StringValue(loader,"mainClass"),NativeDirectory=nativeDir,Classpath=classpath,Vanilla=vanilla,Loader=loader,LoggingArgument=logging };
        }
        static void ValidateLoader(Dictionary<string,object> loader,string mc,string id) {
            if (StringValue(loader,"id") != id || StringValue(loader,"inheritsFrom") != mc || !Regex.IsMatch(StringValue(loader,"mainClass"),@"^[a-zA-Z0-9_$.]+$"))
                throw new IOException("Profil NeoForge incompatible avec Minecraft "+mc+".");
        }
        static void InstallNeoForge(string root,string java,string version,string loaderFile,Action<string,double?> progress,Action<string> log) {
            progress("Téléchargement de NeoForge "+version,null);
            string url = Neo+version+"/neoforge-"+version+"-installer.jar";
            string hash = ReadWeb(url+".sha256").Trim().Split(new[]{' ','\r','\n','\t'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            string installer = SafePath(root,"installers/neoforge-"+version+"-installer.jar");
            Download(url,installer,hash,-1);
            string profiles = SafePath(root,"launcher_profiles.json");
            if (!File.Exists(profiles)) WriteText(profiles,"{\"profiles\":{},\"settings\":{},\"version\":3}");
            progress("Installation de NeoForge",null);
            string command = "-jar "+GameBridge.QuoteArg(installer)+" --installClient "+GameBridge.QuoteArg(root);
            var start = new ProcessStartInfo(java,command) { WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
            using (var process = Process.Start(start)) {
                if (process == null) throw new IOException("Impossible de démarrer l'installateur NeoForge.");
                var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(20*60*1000)) { try { process.Kill(); } catch {} throw new IOException("Installation NeoForge trop longue."); }
                string details = output.GetAwaiter().GetResult()+"\n"+error.GetAwaiter().GetResult();
                WriteText(SafePath(root,"installers/neoforge-install.log"),details);
                log("Installation NeoForge : code "+process.ExitCode+". Journal dans installers/neoforge-install.log.");
                if (process.ExitCode != 0 || !File.Exists(loaderFile)) throw new IOException("L'installation de NeoForge a échoué. Consulte le journal d'installation.");
            }
        }
        static string Arch() { return GameBridge.Architecture() == "aarch64" ? "aarch64" : "amd64"; }
        static bool Allowed(Dictionary<string,object> item) {
            object rules = Get(item,"rules"); if (rules == null) return true;
            bool allowed = false;
            foreach (var raw in Array(rules)) {
                var rule = Object(raw); var os = Child(rule,"os"); var features = Child(rule,"features");
                string name = StringValue(os,"name"), arch = StringValue(os,"arch"), version = StringValue(os,"version");
                if (name.Length > 0 && name != "windows") continue;
                if (arch.Length > 0 && !Regex.IsMatch(Arch(),arch)) continue;
                if (version.Length > 0 && !Regex.IsMatch(Environment.OSVersion.Version.ToString(),version)) continue;
                // No optional features are requested; Quick Play is appended explicitly.
                if (features.Any(f => Convert.ToBoolean(f.Value,CultureInfo.InvariantCulture))) continue;
                allowed = StringValue(rule,"action") == "allow";
            }
            return allowed;
        }
        static string MavenKey(string name) { var p = name.Split(':'); return p.Length >= 3 ? p[0]+":"+p[1]+":"+(p.Length > 3 ? p[3] : "") : name; }
        static string MavenPath(string name) {
            var p=name.Split(':'); if (p.Length < 3 || p.Length > 4 || p.Any(s=>!Regex.IsMatch(s,@"^[a-zA-Z0-9_.+\-]+$"))) throw new IOException("Bibliothèque Maven invalide.");
            return p[0].Replace('.','/')+"/"+p[1]+"/"+p[2]+"/"+p[1]+"-"+p[2]+(p.Length > 3 ? "-"+p[3] : "")+".jar";
        }
        static List<Dictionary<string,object>> MergeLibraries(Dictionary<string,object> vanilla,Dictionary<string,object> loader) {
            var seen=new HashSet<string>();
            return Array(Get(loader,"libraries")).Concat(Array(Get(vanilla,"libraries"))).Select(Object).Where(Allowed)
                .Where(lib=>seen.Add(MavenKey(StringValue(lib,"name")))).ToList();
        }
        static List<string> PrepareLibraries(string root,string nativeDir,List<Dictionary<string,object>> libraries,Action<string,double?> progress) {
            var paths=new List<string>(); int i=0;
            foreach (var lib in libraries) {
                string name=StringValue(lib,"name");
                var downloads=Child(lib,"downloads");
                var artifact=Child(downloads,"artifact");
                string relative=StringValue(artifact,"path");
                if (relative.Length==0) relative=MavenPath(name);
                string path=SafePath(root,"libraries/"+relative);
                if (artifact.Count>0 && StringValue(artifact,"url").Length>0 && StringValue(artifact,"sha1").Length>0) DownloadSpec(artifact,path);
                else if (!File.Exists(path)) throw new IOException("Bibliothèque NeoForge manquante : "+name+". Relance l'installation ou vérifie le journal NeoForge.");
                else if (StringValue(artifact,"sha1").Length>0 && !Verified(path,StringValue(artifact,"sha1"),Number(artifact,"size"))) throw new IOException("Bibliothèque installée corrompue : "+name);
                paths.Add(path);
                if (name.IndexOf(":natives-",StringComparison.Ordinal)>=0) ExtractNatives(path,nativeDir);
                var natives=Child(lib,"natives"); string classifier=StringValue(natives,"windows").Replace("${arch}","64");
                if (classifier.Length>0) {
                    var spec=Child(Child(downloads,"classifiers"),classifier);
                    string native=SafePath(root,"libraries/"+StringValue(spec,"path"));
                    DownloadSpec(spec,native); ExtractNatives(native,nativeDir);
                }
                i++; if(i%5==0 || i==libraries.Count) progress("Bibliothèques Minecraft : "+i+" / "+libraries.Count,100.0*i/Math.Max(1,libraries.Count));
            }
            return paths;
        }
        static void ExtractNatives(string zip,string root) {
            using (var archive=ZipFile.OpenRead(zip)) foreach (var entry in archive.Entries) {
                if (!entry.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) continue;
                string path=SafePath(root,entry.Name); string tmp=path+"."+Guid.NewGuid().ToString("N")+".part";
                try { entry.ExtractToFile(tmp,false); if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path); }
                finally { if(File.Exists(tmp)) File.Delete(tmp); }
            }
        }
        static IEnumerable<string> Arguments(Dictionary<string,object> profile,string kind) {
            foreach (object raw in Array(Get(Child(profile,"arguments"),kind))) {
                if(raw is string) { yield return (string)raw; continue; }
                var item=Object(raw); if(!Allowed(item)) continue;
                object value=Get(item,"value"); if(value is string) yield return (string)value;
                else foreach(object v in Array(value)) if(v is string) yield return (string)v;
            }
        }
        static string Expand(string arg,Dictionary<string,string> variables) {
            return Regex.Replace(arg,@"\$\{([^}]+)\}",m=>{ string value; if(!variables.TryGetValue(m.Groups[1].Value,out value)) throw new IOException("Paramètre Minecraft inconnu : "+m.Groups[1].Value); return value; });
        }
        static string JavaArg(string value) {
            if(value.IndexOfAny(new[]{'\r','\n','\0'})>=0) throw new IOException("Argument Java invalide.");
            return "\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
        }
        internal static void ValidateSession(MinecraftSession session) {
            if(session==null || !Regex.IsMatch(session.Id??"", "^[a-fA-F0-9]{32}$") || !Regex.IsMatch(session.Name??"", "^[a-zA-Z0-9_]{1,16}$") || session.AccessToken!="0")
                throw new IOException("Un profil hors-ligne valide est nécessaire.");
        }
        internal static Process Launch(PreparedMinecraft prepared,Configuration config,Settings settings,MinecraftSession session,Action<string> log) {
            ValidateSession(session);
            string root=prepared.Root;
            // Offline profile uses the standard legacy variables expected by an offline client/server.
            // No Microsoft token is sent or stored.
            var variables=new Dictionary<string,string> {
                {"natives_directory",prepared.NativeDirectory},{"launcher_name","Aragonite"},{"launcher_version","0.6.0"},
                {"classpath",String.Join(";",prepared.Classpath)},{"classpath_separator",";"},{"library_directory",Path.Combine(root,"libraries")},
                {"version_name",prepared.VersionId},{"version_type","release"},{"game_directory",root},{"assets_root",Path.Combine(root,"assets")},
                {"assets_index_name",StringValue(Child(prepared.Vanilla,"assetIndex"),"id")},{"auth_player_name",session.Name},
                {"auth_uuid",session.Id},{"auth_access_token",session.AccessToken},{"auth_session",session.AccessToken},{"user_type","legacy"},
                {"auth_xuid",""},{"clientid",""},{"user_properties","{}"},{"resolution_width","1280"},{"resolution_height","720"}
            };
            var jvm=new List<string> { "-Xms1024M","-Xmx"+Math.Max(1024,settings.ramMb).ToString(CultureInfo.InvariantCulture)+"M" };
            jvm.AddRange(Arguments(prepared.Vanilla,"jvm").Concat(Arguments(prepared.Loader,"jvm")).Select(a=>Expand(a,variables)));
            // The vanilla client jar is on the classpath alongside NeoForge's patched
            // client jar. Ignore it like the official launcher does, otherwise JPMS
            // rejects the duplicate net.minecraft.client.main export.
            jvm.Add("-DignoreList=client-extra,"+prepared.VersionId+".jar,"+StringValue(prepared.Vanilla,"id")+".jar");
            if(!String.IsNullOrWhiteSpace(prepared.LoggingArgument)) jvm.Add(prepared.LoggingArgument);
            jvm.Add(prepared.MainClass);
            string argFile=SafePath(root,"aragonite-jvm.args");
            WriteText(argFile,String.Join(Environment.NewLine,jvm.Select(JavaArg))+Environment.NewLine);
            var game=Arguments(prepared.Vanilla,"game").Concat(Arguments(prepared.Loader,"game")).Select(a=>Expand(a,variables)).ToList();
            game.Add("--quickPlayMultiplayer"); game.Add(GameBridge.ServerAddress(config.server));
            string cmd=GameBridge.QuoteArg("@"+argFile)+" "+String.Join(" ",game.Select(GameBridge.QuoteArg));
            var process=new Process { StartInfo=new ProcessStartInfo(prepared.Java,cmd) { WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true } };
            object gate=new object(); string file=SafePath(root,"aragonite-launch.log");
            DataReceivedEventHandler receive=(sender,e)=>{ if(e.Data==null)return; lock(gate){try{File.AppendAllText(file,e.Data+Environment.NewLine,Utf8);}catch{}} };
            process.OutputDataReceived+=receive; process.ErrorDataReceived+=receive;
            if(!process.Start()) throw new IOException("Minecraft ne démarre pas.");
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
            log("Le processus Java Minecraft a démarré.");
            return process;
        }
        internal static void RunTests() {
            var json=Serializer();
            var vanilla=Object(json.DeserializeObject("{\"libraries\":[{\"name\":\"a:b:1\"},{\"name\":\"a:c:1\"}],\"arguments\":{\"game\":[\"--username\",\"${auth_player_name}\",{\"rules\":[{\"action\":\"allow\",\"features\":{\"is_demo_user\":true}}],\"value\":\"--demo\"}]}}"));
            var loader=Object(json.DeserializeObject("{\"libraries\":[{\"name\":\"a:b:2\"}],\"arguments\":{\"game\":[\"--launchTarget\",\"forgeclient\"]}}"));
            if(MergeLibraries(vanilla,loader).Count!=2 || StringValue(MergeLibraries(vanilla,loader)[0],"name")!="a:b:2" || Arguments(vanilla,"game").Contains("--demo")) throw new Exception("Test de fusion Minecraft échoué.");
            if(Expand("${auth_player_name}",new Dictionary<string,string>{{"auth_player_name","Player"}})!="Player") throw new Exception("Test des arguments échoué.");
            if(MavenPath("net.example:sample:1.0:client")!="net/example/sample/1.0/sample-1.0-client.jar") throw new Exception("Test Maven échoué.");
            bool denied=false; try{SafePath(Path.GetTempPath(),"../bad");}catch(IOException){denied=true;} if(!denied)throw new Exception("Test de chemin non sûr échoué.");
            denied=false; try{Launch(null,null,null,null,message=>{});}catch(IOException){denied=true;} if(!denied)throw new Exception("Lancement sans profil hors-ligne accepté.");
            ValidateSession(OfflineProfile.Create("Steve"));
            var tokenised=new MinecraftSession { Id="5627dd98e6be3c21b8a8e92344183641", Name="Steve", AccessToken="token" };
            denied=false; try{ValidateSession(tokenised);}catch(IOException){denied=true;} if(!denied)throw new Exception("Jeton non hors-ligne accepté.");
        }
    }
}

