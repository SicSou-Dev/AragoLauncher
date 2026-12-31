using System;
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
using System.Web.Script.Serialization;

namespace Aragonite {
    // Shared download and Windows Java runtime support. No third-party launcher.
    internal static class GameBridge {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        internal static string GameDirectory(string root) { return Path.Combine(root, "instance"); }
        internal static void Validate(Configuration config) {
            if (config.minecraft == null || !Regex.IsMatch(config.minecraft.version ?? "", @"^1\.[0-9]{1,2}(?:\.[0-9]{1,2})?$"))
                throw new IOException("Renseigne la version exacte de Minecraft dans la configuration Aragonite.");
            if (!String.Equals(config.minecraft.loader, "neoforge", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cette version Windows est prévue pour NeoForge.");
            if (!Regex.IsMatch(config.minecraft.loaderVersion ?? "", @"^[0-9]+\.[0-9]+\.[0-9]+(?:-beta)?$"))
                throw new IOException("Renseigne la version exacte de NeoForge dans la configuration Aragonite.");
            string[] mc = config.minecraft.version.Split('.');
            string prefix = mc[1] + "." + (mc.Length == 3 ? mc[2] : "0") + ".";
            if (!config.minecraft.loaderVersion.StartsWith(prefix, StringComparison.Ordinal))
                throw new IOException("La version NeoForge ne correspond pas à Minecraft " + config.minecraft.version + ".");
            ServerAddress(config.server);
        }

        internal static string ServerAddress(Server server) {
            if (server == null || String.IsNullOrWhiteSpace(server.host) || server.host.Length > 253 ||
                server.host != server.host.Trim() || server.port < 1 || server.port > 65535)
                throw new IOException("Adresse du serveur Aragonite invalide.");
            string host = server.host;
            IPAddress ip;
            if (IPAddress.TryParse(host.Trim('[', ']'), out ip)) {
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) host = "[" + ip + "]";
                else host = ip.ToString();
            } else if (Uri.CheckHostName(host) != UriHostNameType.Dns || !Regex.IsMatch(host, @"^[A-Za-z0-9.-]+$"))
                throw new IOException("Adresse du serveur Aragonite invalide.");
            return host + ":" + server.port.ToString(CultureInfo.InvariantCulture);
        }

        internal static string QuoteArg(string value) {
            if (value == null) throw new ArgumentNullException("value");
            // Windows CommandLineToArgvW-compatible quoting, including trailing slashes.
            var result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value) {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') result.Append('\\', slashes * 2 + 1).Append('"');
                else result.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }
        internal static string EnsureJava(string root, Configuration config, Settings settings, Action<string,double?> progress) {
            int major = RequiredJava(config);
            if (!String.IsNullOrWhiteSpace(settings.javaPath)) {
                string path = Path.GetFullPath(settings.javaPath);
                if (!File.Exists(path) || !IsJava(path, major)) throw new IOException("Le Java sélectionné doit être Java " + major + " 64 bits. Choisis Automatique dans les paramètres.");
                if (Path.GetFileName(path).Equals("javaw.exe", StringComparison.OrdinalIgnoreCase)) path=Path.Combine(Path.GetDirectoryName(path),"java.exe");
                return path;
            }
            string arch = Architecture();
            string runtime = Path.Combine(root, "runtimes", "java-" + major + "-" + arch);
            string found = FindJava(runtime);
            if (found != null && IsJava(found, major)) return found;
            progress("Recherche de Java " + major, null);
            var releases = ReadJson<AdoptiumRelease[]>("https://api.adoptium.net/v3/assets/latest/" + major + "/hotspot?architecture=" + arch + "&image_type=jre&os=windows&vendor=eclipse");
            var package = releases == null ? null : releases.Select(r => r.binary == null ? null : r.binary.package).FirstOrDefault(p => p != null && p.size > 0 && Regex.IsMatch(p.checksum ?? "", @"^[a-fA-F0-9]{64}$"));
            if (package == null) throw new IOException("Java " + major + " n'est pas disponible pour ce PC.");
            InstallArchive(runtime, package.link, package.checksum, package.size, "Téléchargement de Java " + major, progress, stage => {
                var candidate = FindJava(stage);
                if (candidate == null || !IsJava(candidate, major)) throw new IOException("Java téléchargé est incompatible.");
            });
            found = FindJava(runtime);
            if (found == null || !IsJava(found, major)) throw new IOException("Java n'a pas pu être installé.");
            return found;
        }
        internal static int RequiredJava(Configuration config) {
            string[] mc = config.minecraft.version.Split('.');
            int minor = Int32.Parse(mc[1], CultureInfo.InvariantCulture), patch = mc.Length == 3 ? Int32.Parse(mc[2], CultureInfo.InvariantCulture) : 0;
            return minor >= 21 || (minor == 20 && patch >= 5) ? 21 : 17;
        }
        internal static string Architecture() {
            if (!Environment.Is64BitOperatingSystem) throw new IOException("Minecraft NeoForge nécessite Windows 64 bits.");
            string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
            return arch.Equals("ARM64", StringComparison.OrdinalIgnoreCase) ? "aarch64" : "x64";
        }
        static string FindJava(string directory) {
            if (!Directory.Exists(directory)) return null;
            var direct = Path.Combine(directory, "bin", "java.exe");
            if (File.Exists(direct)) return direct;
            foreach (string sub in Directory.GetDirectories(directory)) {
                string candidate = Path.Combine(sub, "bin", "java.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }
        static bool IsJava(string executable, int major) {
            try {
                // javaw.exe suppresses version output; prefer its java.exe sibling.
                if (Path.GetFileName(executable).Equals("javaw.exe", StringComparison.OrdinalIgnoreCase))
                    executable = Path.Combine(Path.GetDirectoryName(executable), "java.exe");
                using (var p = Process.Start(new ProcessStartInfo(executable, "-version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })) {
                    var stderr = p.StandardError.ReadToEndAsync(); var stdout = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(10000)) { try { p.Kill(); } catch {} return false; }
                    string version = stderr.GetAwaiter().GetResult() + stdout.GetAwaiter().GetResult();
                    return p.ExitCode == 0 && Regex.IsMatch(version, "version\\s+\"" + major + @"(?:[.\-+"" ])") && version.IndexOf("64-Bit", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            } catch { return false; }
        }
        class AdoptiumRelease { public AdoptiumBinary binary { get; set; } }
        class AdoptiumBinary { public AdoptiumPackage package { get; set; } }
        class AdoptiumPackage { public string link { get; set; } public string checksum { get; set; } public long size { get; set; } }
        static T ReadJson<T>(string url) {
            using (var response = Fetch(url)) using (var reader = new StreamReader(response.GetResponseStream())) return Json.Deserialize<T>(reader.ReadToEnd());
        }
        static HttpWebResponse Fetch(string url) {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https" || !String.IsNullOrEmpty(uri.UserInfo))
                throw new IOException("Adresse de téléchargement non sécurisée.");
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent = "AragoniteLauncher/0.6.1";
            request.Accept = "*/*"; request.Timeout = 30000; request.ReadWriteTimeout = 45000; request.MaximumAutomaticRedirections = 8;
            var response = (HttpWebResponse)request.GetResponse();
            if (response.ResponseUri.Scheme != "https") { response.Close(); throw new IOException("Redirection non sécurisée."); }
            return response;
        }
        static void InstallArchive(string target, string url, string hash, long size, string phase, Action<string,double?> progress, Action<string> validate) {
            if (!Regex.IsMatch(hash ?? "", @"^[a-fA-F0-9]{64}$") || size < 1 || size > 1024L * 1024 * 1024) throw new IOException("Archive invalide.");
            string parent = Path.GetDirectoryName(target);
            Directory.CreateDirectory(parent);
            if (Directory.Exists(target)) throw new IOException("Installation existante incomplète : " + target + ". Contacte l'équipe Aragonite.");
            string staging = Path.Combine(parent, ".download-" + Guid.NewGuid().ToString("N"));
            string archive = staging + ".zip";
            Directory.CreateDirectory(staging);
            try {
                progress(phase, 0);
                using (var response = Fetch(url)) using (var input = response.GetResponseStream()) using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write)) {
                    long written = 0; int last = -1; byte[] buffer = new byte[65536];
                    for (int read; (read = input.Read(buffer, 0, buffer.Length)) > 0;) {
                        written += read; if (written > size) throw new IOException("Taille de téléchargement incorrecte.");
                        output.Write(buffer, 0, read);
                        int percent = (int)(100 * written / size);
                        if (percent != last) { last = percent; progress(phase, percent); }
                    }
                    if (written != size) throw new IOException("Téléchargement incomplet. Réessaie.");
                }
                using (var sha = SHA256.Create()) using (var input = File.OpenRead(archive)) {
                    string digest = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                    if (!digest.Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new IOException("L'intégrité SHA-256 de l'archive ne correspond pas.");
                }
                progress("Installation des composants vérifiés", null);
                ExtractArchive(archive, staging);
                validate(staging);
                Directory.Move(staging, target);
            } finally {
                if (File.Exists(archive)) File.Delete(archive);
                // Only remove the unique staging directory created above; never a
                // user-selected location or existing installation.
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }
        internal static void ExtractArchive(string archive, string staging) {
            string root = Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            long total = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.OpenRead(archive)) {
                if (zip.Entries.Count > 25000) throw new IOException("Archive trop volumineuse.");
                foreach (var entry in zip.Entries) {
                    string relative = entry.FullName.Replace('\\', '/');
                    bool directory = relative.EndsWith("/");
                    string[] parts = relative.TrimEnd('/').Split('/');
                    if (parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.EndsWith(".") || p.EndsWith(" ") ||
                         p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(p, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", RegexOptions.IgnoreCase)))
                        throw new IOException("Chemin interdit dans l'archive.");
                    string destination = Path.GetFullPath(Path.Combine(root, String.Join(Path.DirectorySeparatorChar.ToString(), parts)));
                    if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !seen.Add(destination)) throw new IOException("Chemin d'archive non autorisé.");
                    checked { total += entry.Length; }
                    if (total > 2L * 1024 * 1024 * 1024) throw new IOException("Archive trop volumineuse.");
                    if (directory) Directory.CreateDirectory(destination);
                    else { Directory.CreateDirectory(Path.GetDirectoryName(destination)); entry.ExtractToFile(destination, false); }
                }
            }
        }

        internal static void RunTests() {
            string root = Path.Combine(Path.GetTempPath(), "aragonite-bridge-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                var config = new Configuration { minecraft = new Minecraft { version = "1.21.1", loader = "neoforge", loaderVersion = "21.1.218" }, server = new Server { host = "play.aragonite.fr", port = 25565 } };
                Validate(config);
                if (ServerAddress(config.server) != "play.aragonite.fr:25565" || RequiredJava(config) != 21)
                    throw new Exception("Validation des paramètres Minecraft échouée.");                config.minecraft.loaderVersion = "20.4.1";
                bool refused = false; try { Validate(config); } catch (IOException) { refused = true; }
                if (!refused) throw new Exception("Version de NeoForge incompatible acceptée.");
                string zip = Path.Combine(root, "test.zip"), extract = Path.Combine(root, "extract");
                Directory.CreateDirectory(extract);
                using (var file = ZipFile.Open(zip, ZipArchiveMode.Create)) {
                    var entry = file.CreateEntry("nested/test.txt"); using (var writer = new StreamWriter(entry.Open())) writer.Write("test");
                }
                ExtractArchive(zip, extract);
                if (File.ReadAllText(Path.Combine(extract, "nested", "test.txt")) != "test") throw new Exception("Échec de l'extraction.");
                string bad = Path.Combine(root, "bad.zip");
                using (var file = ZipFile.Open(bad, ZipArchiveMode.Create)) file.CreateEntry("../escape.txt");
                refused = false; try { ExtractArchive(bad, extract); } catch (IOException) { refused = true; }
                if (!refused || File.Exists(Path.Combine(root, "escape.txt"))) throw new Exception("Archive non sûre acceptée.");
            } finally { Directory.Delete(root, true); }
        }
    }
}

