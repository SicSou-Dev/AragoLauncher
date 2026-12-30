using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Aragonite Launcher")]
[assembly: AssemblyDescription("Launcher Windows pour le serveur Minecraft Aragonite")]
[assembly: AssemblyCompany("Aragonite")]
[assembly: AssemblyProduct("Aragonite Launcher")]
[assembly: AssemblyVersion("0.6.0.0")]
[assembly: AssemblyFileVersion("0.6.0.0")]

namespace Aragonite {
    public class Configuration {
        public Brand brand { get; set; }
        public Server server { get; set; }
        public Minecraft minecraft { get; set; }
        public string manifestUrl { get; set; }
        public string githubRepository { get; set; }
        public string updateUrl { get; set; }
        public string discordApplicationId { get; set; } public string discordAssetKey { get; set; }
    }
    public class Brand { public string name { get; set; } public string accent { get; set; } public string accentStrong { get; set; } public string tagline { get; set; } }
    public class Server { public string host { get; set; } public int port { get; set; } }
    public class Minecraft { public string version { get; set; } public string loader { get; set; } public string loaderVersion { get; set; } }
    public class Settings { public int ramMb { get; set; } public string javaPath { get; set; } public bool closeOnLaunch { get; set; } public bool? discordEnabled { get; set; } public string offlineUsername { get; set; } }
    public class Manifest { public int schemaVersion { get; set; } public string release { get; set; } public List<ModFile> files { get; set; } }
    public class ModFile { public string path { get; set; } public string url { get; set; } public string sha256 { get; set; } public long size { get; set; } }
    public class Ping { public string State; public int? Online; public int? Max; public long? Milliseconds; }
    public class SyncResult { public int Total; public int Downloaded; }

    static class Program {
        [STAThread] public static int Main(string[] args) {
            try {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                ServicePointManager.DefaultConnectionLimit = 12;
                var app = new Application();
                bool renderTest = args.Contains("--render-test");
                var launcher = new Launcher(args.Contains("--self-test") || renderTest);
                if (args.Contains("--self-test") || renderTest) {
                    int width = args.Contains("--small") ? 1050 : 1280, height = args.Contains("--small") ? 720 : 820;
                    string view = args.Contains("--profile") ? "profile" : args.Contains("--intro-progress") ? "intro-progress" : args.Contains("--intro-loading") ? "intro-loading" : args.Contains("--intro") ? "intro" : args.Contains("--settings") ? "settings" : args.Contains("--logs") ? "logs" : "home";
                    if(view=="profile") launcher.Navigate("Profil"); else if (view == "settings") launcher.Navigate("Paramètres"); else if (view == "logs") launcher.Navigate("Journal"); else if(view=="intro") launcher.PreviewIntro(true); else if(view=="intro-progress") launcher.RenderIntroProgress(); else if(view=="intro-loading") launcher.RenderIntroLoading();
                    var content = (UIElement)launcher.Window.Content; content.Measure(new Size(width,height)); content.Arrange(new Rect(0,0,width,height)); content.UpdateLayout();
                    if(view=="intro-progress") { launcher.RenderIntroProgress(); content.UpdateLayout(); }
                    if(view=="intro-loading") { launcher.RenderIntroLoading(); content.UpdateLayout(); }
                    if (renderTest && args.Contains("--bottom") && view != "intro" && view != "intro-progress" && view != "intro-loading") { var scroller = launcher.Window.FindName("MainScroll") as ScrollViewer; if (scroller != null) { scroller.ScrollToVerticalOffset(scroller.ScrollableHeight); content.UpdateLayout(); } }
                    if (renderTest) { var bitmap = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32); bitmap.Render(content); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AragoniteLauncher-render-" + view + (args.Contains("--small") ? "-small" : "") + ".png"))) encoder.Save(output); }
                    if (!renderTest) { Launcher.RunSmokeTests(); GameBridge.RunTests(); NativeMinecraft.RunTests(); OfflineProfile.RunTests(); SkinView.RunTests(); DiscordPresence.RunTests(); }
                    return 0;
                }
                if(args.Contains("--intro-preview")) launcher.PreviewIntro(false);
                return app.Run(launcher.Window);
            } catch (Exception ex) {
                if (args.Contains("--self-test") || args.Contains("--render-test")) { File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AragoniteLauncher-selftest-error.txt"), ex.ToString()); return 1; }
                MessageBox.Show(ex.Message, "Aragonite Launcher", MessageBoxButton.OK, MessageBoxImage.Error); return 1;
            }
        }
    }
    public class Launcher {
        [StructLayout(LayoutKind.Sequential)]
        struct DnsRecordHeader { public IntPtr Next; public IntPtr Name; public ushort Type; public ushort DataLength; public uint Flags; public uint Ttl; public uint Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct DnsSrvData { public IntPtr Target; public ushort Priority; public ushort Weight; public ushort Port; public ushort Padding; }
        sealed class ServerEndpoint { public string Host; public int Port; public ushort Priority; }
        [DllImport("dnsapi.dll", CharSet = CharSet.Unicode, EntryPoint = "DnsQuery_W", ExactSpelling = true)]
        static extern int DnsQuery(string name, ushort type, uint options, IntPtr extra, out IntPtr records, IntPtr reserved);
        [DllImport("dnsapi.dll", EntryPoint = "DnsRecordListFree", ExactSpelling = true)]
        static extern void DnsRecordListFree(IntPtr records, int freeType);

        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        public Window Window { get; private set; }
        readonly Configuration config;
        readonly string dataDir, gameDir, settingsPath;
        Settings settings;
        int maxRam;
        bool pingBusy, modBusy, playBusy;
        MinecraftSession currentSession;
        readonly LaunchCinematic cinematic;
        SkinView homeSkin,profileSkin;
        BitmapSource draftSkin;
        DiscordPresence discord;
        string previousServerState = "";
        DispatcherTimer timer, ambientTimer;
        double ambientClock;
        AmbientField ambientField, heroField, profileField;
        RotateTransform heroRingSpin, profileRingSpin, profileRingSpin2;
        TranslateTransform heroSheenShift;

        public Launcher(bool selfTest) {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Launcher.xaml")) Window = (Window)XamlReader.Load(stream);
            using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("aragonite.ico")) if (icon != null) { var decoder = new IconBitmapDecoder(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); if (decoder.Frames.Count > 0) Window.Icon = decoder.Frames[0]; }
            using (var image = Assembly.GetExecutingAssembly().GetManifestResourceStream("hero-image.png")) if (image != null) { var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = image; bitmap.EndInit(); bitmap.Freeze(); Find<Image>("HeroImage").Source = bitmap; }
            cinematic=new LaunchCinematic((Grid)Window.Content,Find<Image>("HeroImage").Source);
            Find<Grid>("HeroContent").SizeChanged += delegate(object sender, SizeChangedEventArgs e) { var grid = (Grid)sender; if (grid.ActualWidth > 0 && grid.ActualHeight > 0) grid.Clip = new RectangleGeometry(new Rect(0,0,grid.ActualWidth,grid.ActualHeight),21,21); };
            ambientField = new AmbientField(false, 46, 9127) { Time = 21.0 }; Find<Grid>("AmbientHost").Children.Add(ambientField);
            heroField = new AmbientField(true, 26, 4171) { Time = 18.0 }; Find<Grid>("HeroFx").Children.Add(heroField);
            profileField = new AmbientField(true, 20, 7331) { Time = 14.0 }; Find<Grid>("ProfileFx").Children.Add(profileField);
            heroRingSpin = Window.FindName("HeroRingSpin") as RotateTransform;
            profileRingSpin = Window.FindName("ProfileRingSpin") as RotateTransform;
            profileRingSpin2 = Window.FindName("ProfileRingSpin2") as RotateTransform;
            heroSheenShift = Window.FindName("HeroSheenShift") as TranslateTransform;
            Find<Grid>("ProfileStage").SizeChanged += delegate(object sender, SizeChangedEventArgs e) { var grid = (Grid)sender; if (grid.ActualWidth > 0 && grid.ActualHeight > 0) grid.Clip = new RectangleGeometry(new Rect(0,0,grid.ActualWidth,grid.ActualHeight),17,17); };
            Find<Grid>("LogTerminal").SizeChanged += delegate(object sender, SizeChangedEventArgs e) { var grid = (Grid)sender; if (grid.ActualWidth > 0 && grid.ActualHeight > 0) grid.Clip = new RectangleGeometry(new Rect(0,0,grid.ActualWidth,grid.ActualHeight),14,14); };
            config = LoadConfig();
            dataDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AragoniteLauncher");
            gameDir = GameBridge.GameDirectory(dataDir);
            settingsPath = System.IO.Path.Combine(dataDir, "settings.json");
            maxRam = Math.Max(1024, (int)Math.Min(int.MaxValue, Math.Floor(PhysicalMemoryMb() * 0.75 / 512) * 512));
            settings = new Settings { ramMb = Math.Min(4096, maxRam), javaPath = "", closeOnLaunch = false };
            if (!selfTest) { try { if (File.Exists(settingsPath)) settings = json.Deserialize<Settings>(File.ReadAllText(settingsPath)) ?? settings; } catch {} }
            settings.ramMb = Math.Max(1024, Math.Min(maxRam, settings.ramMb));
            try { Window.Resources["AccentBrush"] = Brush(config.brand.accent); Window.Resources["StrongBrush"] = Brush(config.brand.accentStrong); } catch {}
            Initialise(); InitialiseProfile(selfTest); Navigate("Accueil");
            if (!selfTest) {
                Window.Loaded += async delegate { await RefreshServer(); };
                timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) }; timer.Tick += async delegate { await RefreshServer(); }; timer.Start();
                if (SystemParameters.ClientAreaAnimation) {
                    ambientTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
                    ambientTimer.Tick += delegate {
                        ambientClock += 0.033;
                        Find<Ellipse>("HeroAmbient").Opacity = 0.52 + 0.16 * Math.Sin(ambientClock * 1.2);
                        Find<Border>("PlayGlow").Opacity = 0.51 + 0.15 * Math.Sin(ambientClock * 0.8 + 1.1);
                        AnimateAmbient(ambientClock);
                    };
                    ambientTimer.Start();
                }
                Window.Closed += delegate { timer.Stop(); if(ambientTimer!=null)ambientTimer.Stop(); if(discord!=null)discord.Dispose(); };
            }
        }
        void AnimateAmbient(double t) {
            if (ambientField != null) { ambientField.Time = t; ambientField.InvalidateVisual(); }
            if (heroField != null) { heroField.Time = t; heroField.InvalidateVisual(); }
            if (profileField != null) { profileField.Time = t; profileField.InvalidateVisual(); }
            if (heroRingSpin != null) heroRingSpin.Angle = 18 - t * 7.5;
            if (profileRingSpin != null) profileRingSpin.Angle = 14 + t * 6.5;
            if (profileRingSpin2 != null) profileRingSpin2.Angle = -20 - t * 4.5;
            if (heroSheenShift != null) heroSheenShift.X = -110 + ((t * 38.0 + 590.0) % 1400.0);
        }
        T Find<T>(string name) where T : FrameworkElement { var element = Window.FindName(name) as T; if (element == null) throw new InvalidOperationException("Élément absent : " + name); return element; }
        void Set(string name, string text) { Find<TextBlock>(name).Text = text; if(name=="Notice" && cinematic!=null && playBusy) cinematic.Detail(text); }
        static SolidColorBrush Brush(string color) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
        Configuration LoadConfig() {
            Configuration result = null;
            try { var file = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "aragonite.json"); if (File.Exists(file)) result = json.Deserialize<Configuration>(File.ReadAllText(file)); } catch {}
            if (result == null) using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("aragonite.json")) using (var reader = new StreamReader(stream)) result = json.Deserialize<Configuration>(reader.ReadToEnd());
            if (result.brand == null) result.brand = new Brand { name = "Aragonite", accent = "#AD92FF", accentStrong = "#7655E7", tagline = "Ton aventure commence ici." };
            if (result.server == null) result.server = new Server { host = "play.aragonite.fr", port = 25565 };
            if (result.server.port < 1 || result.server.port > 65535) result.server.port = 25565;
            if (result.minecraft == null) result.minecraft = new Minecraft { loader = "neoforge" };
            return result;
        }
        void Initialise() {
            string version = String.IsNullOrWhiteSpace(config.minecraft.version) ? "À confirmer" : config.minecraft.version;
            string loader = String.IsNullOrWhiteSpace(config.minecraft.loader) ? "Vanilla" : config.minecraft.loader.Equals("neoforge", StringComparison.OrdinalIgnoreCase) ? "NeoForge" : char.ToUpperInvariant(config.minecraft.loader[0]) + config.minecraft.loader.Substring(1);
            string address = String.IsNullOrWhiteSpace(config.server.host) ? "À configurer" : config.server.host + (config.server.port == 25565 ? "" : ":" + config.server.port);
            Set("Tagline", config.brand.tagline ?? "Ton aventure commence ici.");
            Set("GameVersion", version == "À confirmer" ? "Minecraft" : "Minecraft " + version); Set("LoaderLabel", loader + (String.IsNullOrWhiteSpace(config.minecraft.loaderVersion) ? " · À configurer" : " " + config.minecraft.loaderVersion));
            Set("Address", address); Set("ConfigServer", address); Set("ConfigLoader", loader); Set("ConfigVersion", version);
            bool testPack = String.IsNullOrWhiteSpace(config.manifestUrl);
            Set("ModpackTitle", testPack ? "Profil de test" : "Prêt à vérifier");
            if (testPack) Set("ModpackDetail", "");
            Set("ProgressDetail", NativeMinecraft.IsPrepared(gameDir,config) ? "Prêt à vérifier le jeu" : "Prêt pour la première installation");
            Set("Notice", "");
            Set("ConfigUpdates", String.IsNullOrWhiteSpace(config.githubRepository) && String.IsNullOrWhiteSpace(config.updateUrl) ? "À configurer" : "GitHub Releases");
            if (!String.IsNullOrWhiteSpace(config.githubRepository) || !String.IsNullOrWhiteSpace(config.updateUrl)) Set("UpdateDetail", "Canal GitHub configuré.");
            Find<Slider>("RamSlider").Maximum = maxRam; Find<Slider>("RamSlider").Value = settings.ramMb; Set("RamMax", FormatRam(maxRam)); Set("RamText", FormatRam(settings.ramMb));
            Find<CheckBox>("HideOnLaunch").IsChecked = settings.closeOnLaunch; Set("JavaPath", String.IsNullOrWhiteSpace(settings.javaPath) ? "Sélection automatique" : settings.javaPath);
            Find<Button>("HomeNav").Click += delegate { Navigate("Accueil"); }; Find<Button>("SidebarProfileBtn").Click += delegate { Navigate("Profil"); }; Find<Button>("SettingsNav").Click += delegate { Navigate("Paramètres"); }; Find<Button>("LogsNav").Click += delegate { Navigate("Journal"); };
            Find<Button>("MinBtn").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Find<Button>("MaxBtn").Click += delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Find<Button>("CloseBtn").Click += delegate { Window.Close(); };
            Window.StateChanged += delegate { Find<Button>("MaxBtn").Content = Window.WindowState == WindowState.Maximized ? "❐" : "□"; };
            Find<Button>("RefreshBtn").Click += async delegate { await RefreshServer(); };
            Find<Button>("PlayBtn").Click += async delegate { await PlayGame(); };
            Find<Button>("IntroPreviewBtn").Click+=delegate { if(!playBusy) PreviewIntro(false); };
            Window.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e) { if(e.Key==System.Windows.Input.Key.Escape && cinematic.Visible) { cinematic.Dismiss();e.Handled=true; } };
            Find<Button>("ModsBtn").Click += async delegate { await SyncMods(); };
            Find<Button>("UpdatesBtn").Click += async delegate { await CheckUpdates(); };
            Find<Slider>("RamSlider").ValueChanged += delegate { Set("RamText", FormatRam((int)Find<Slider>("RamSlider").Value)); };
            Find<Button>("SaveBtn").Click += delegate { SaveSettings(); };
            Find<Button>("JavaBtn").Click += delegate { var dlg = new OpenFileDialog { Filter = "Java (java.exe)|java.exe|Tous les exécutables|*.exe", Title = "Sélectionner Java" }; if (dlg.ShowDialog(Window) == true) { settings.javaPath = dlg.FileName; Set("JavaPath", settings.javaPath); SaveSettings(); } };
            Find<Button>("AutoJavaBtn").Click += delegate { settings.javaPath = ""; Set("JavaPath", "Sélection automatique"); SaveSettings(); };
            Find<Button>("FolderBtn").Click += delegate { try { Directory.CreateDirectory(gameDir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + gameDir + "\"") { UseShellExecute = true }); } catch (Exception ex) { Notify("Dossier indisponible", ex.Message); } };
            Find<Button>("CopyLogBtn").Click += delegate { try { Clipboard.SetText(Find<TextBox>("LogBox").Text); } catch {} };
            Log("Aragonite Launcher Windows — version 0.6.0");
        }
        static string DefaultOfflineUsername() {
            string name=Regex.Replace(Environment.UserName??"","[^A-Za-z0-9_]","");
            if(name.Length>16)name=name.Substring(0,16);
            return name.Length==0?"Joueur":name;
        }
        string OfflineUsername() {
            string name=settings.offlineUsername;
            return !String.IsNullOrEmpty(name)&&Regex.IsMatch(name,"^[A-Za-z0-9_]{1,16}$")?name:DefaultOfflineUsername();
        }
        void PersistSettings() {
            try { Directory.CreateDirectory(dataDir); File.WriteAllText(settingsPath,json.Serialize(settings)); }
            catch { Log("Paramètres non enregistrés."); }
        }
        void SaveOfflineProfile() {
            string name=(Find<TextBox>("OfflineName").Text??"").Trim();
            if(!Regex.IsMatch(name,"^[A-Za-z0-9_]{1,16}$")) {
                Set("OfflineStatus","Pseudo invalide : 1 à 16 caractères (lettres, chiffres ou _).");
                return;
            }
            settings.offlineUsername=name;PersistSettings();
            currentSession=OfflineProfile.Create(name);
            ShowProfile();
            Set("OfflineStatus","Pseudo enregistré : "+name);
            Log("Profil sélectionné : "+name);
        }
        void InitialiseProfile(bool selfTest) {
            homeSkin=new SkinView(Find<Viewport3D>("SkinHomeView"),36);
            profileSkin=new SkinView(Find<Viewport3D>("SkinPreview"),39);
            Find<Button>("SkinHomeBtn").Click+=delegate { Navigate("Profil"); };
            Find<Button>("ProfileNav").Click+=delegate { Navigate("Profil"); };
            Find<Button>("SkinRotateLeft").Click+=delegate { profileSkin.Rotate(-45); };
            Find<Button>("SkinRotateRight").Click+=delegate { profileSkin.Rotate(45); };
            Find<Button>("SkinReset").Click+=delegate { profileSkin.Reset(); };
            Find<Button>("SkinImport").Click+=delegate { ImportSkin(); };
            Find<Button>("SkinRestore").Click+=delegate { draftSkin=null;ShowSkin(); };
            Find<CheckBox>("SkinSlim").Checked+=delegate { if(draftSkin!=null)profileSkin.Show(draftSkin,true); };
            Find<CheckBox>("SkinSlim").Unchecked+=delegate { if(draftSkin!=null)profileSkin.Show(draftSkin,false); };
            Find<TextBox>("OfflineName").Text=OfflineUsername();
            Find<Button>("OfflineSave").Click+=delegate { SaveOfflineProfile(); };
            Set("OfflineStatus","Profil prêt.");
            currentSession=OfflineProfile.Create(OfflineUsername());
            ShowProfile();
            var toggle=Find<CheckBox>("DiscordToggle");toggle.IsChecked=settings.discordEnabled!=false;
            if(!selfTest)discord=new DiscordPresence(config.discordApplicationId,config.discordAssetKey,toggle.IsChecked==true,message=>{
                if(!Window.Dispatcher.HasShutdownStarted)Window.Dispatcher.BeginInvoke(new Action(()=>Set("DiscordStatus",message)));
            });
            toggle.Checked+=delegate { DiscordPreference(true); };
            toggle.Unchecked+=delegate { DiscordPreference(false); };
            ShowSkin();
        }
        void DiscordPreference(bool enabled) {
            settings.discordEnabled=enabled;if(discord!=null)discord.Enable(enabled);
            try{Directory.CreateDirectory(dataDir);File.WriteAllText(settingsPath,json.Serialize(settings));}catch{Log("Préférence Discord non enregistrée.");}
        }
        void RefreshProfileButtons() {
            bool busy=playBusy||modBusy;
            Find<Button>("OfflineSave").IsEnabled=!busy;
            Find<TextBox>("OfflineName").IsEnabled=!busy;
            Find<Button>("SkinImport").IsEnabled=!busy;
            Find<Button>("SkinRestore").IsEnabled=!busy&&draftSkin!=null;
            Find<CheckBox>("SkinSlim").IsEnabled=!busy&&draftSkin!=null&&draftSkin.PixelHeight==64;
        }
        void ShowSkin() {
            homeSkin.Show(null,false);
            Set("SkinHomeName",currentSession==null?"Profil de démonstration":currentSession.Name);
            bool slim=draftSkin!=null&&draftSkin.PixelHeight==64&&Find<CheckBox>("SkinSlim").IsChecked==true;
            profileSkin.Show(draftSkin,slim);
            Find<CheckBox>("SkinSlim").IsChecked=slim;
            Set("SkinStatus",draftSkin!=null?"Aperçu local du skin importé — aucun envoi vers un compte Minecraft officiel.":"Skin de démonstration. Importe un PNG pour le prévisualiser localement.");
            RefreshProfileButtons();
        }
        void ShowProfile() {
            Set("ProfileName",currentSession.Name);
            Set("SidebarProfileName",currentSession.Name);
            Set("SkinHomeName",currentSession.Name);
            if(Find<TextBox>("OfflineName").Text!=currentSession.Name)Find<TextBox>("OfflineName").Text=currentSession.Name;
            ShowSkin();
        }
        void ImportSkin() {
            var dialog=new OpenFileDialog{Title="Sélectionner un skin Minecraft",Filter="Skin PNG (*.png)|*.png"};
            if(dialog.ShowDialog(Window)!=true)return;
            try{
                var png=SkinView.ReadLocal(dialog.FileName);var image=SkinView.Decode(png);
                draftSkin=image;
                bool slim=image.PixelHeight==64&&Find<CheckBox>("SkinSlim").IsChecked==true;
                Find<CheckBox>("SkinSlim").IsChecked=slim;
                profileSkin.Show(image,slim);
                Set("SkinStatus",System.IO.Path.GetFileName(dialog.FileName)+" · aperçu local (aucun envoi vers Minecraft).");
                RefreshProfileButtons();
            }catch(Exception ex){Set("SkinStatus",ex.Message);}
        }
        public void PreviewIntro(bool renderOnly) { cinematic.Show(true,config.minecraft.version,config.minecraft.loaderVersion,renderOnly); }
        public void RenderIntroProgress() { cinematic.Show(false,config.minecraft.version,config.minecraft.loaderVersion,true); cinematic.Update("Téléchargement des ressources Minecraft",62); cinematic.Detail("Rendu de test — aucune opération de téléchargement."); cinematic.Draw(3.2); }
        public void RenderIntroLoading() { cinematic.Show(false,config.minecraft.version,config.minecraft.loaderVersion,true); cinematic.BeginLoading(); cinematic.Draw(3.2); }
        public void Navigate(string page) {
            Set("PageTitle", page == "Profil" ? "Mon profil" : page);
            Find<StackPanel>("HomePanel").Visibility = page == "Accueil" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("ProfilePanel").Visibility = page == "Profil" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("SettingsPanel").Visibility = page == "Paramètres" ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("LogsPanel").Visibility = page == "Journal" ? Visibility.Visible : Visibility.Collapsed;
            Brush accent = (Brush)Window.Resources["AccentBrush"];
            Color accentColor = ((SolidColorBrush)accent).Color;
            Brush activeBorder = new SolidColorBrush(Color.FromArgb(0x8C, accentColor.R, accentColor.G, accentColor.B));
            Brush activeBg = (Brush)Window.Resources["ActiveNavBrush"];
            foreach (var name in new [] { "HomeNav", "ProfileNav", "SettingsNav", "LogsNav" }) { var btn = Find<Button>(name); bool active = Convert.ToString(btn.Tag) == page; btn.Background = active ? activeBg : Brushes.Transparent; btn.BorderBrush = active ? activeBorder : Brushes.Transparent; btn.BorderThickness = active ? new Thickness(1) : new Thickness(0); btn.Foreground = active ? accent : Brush("#A3ACC6"); }
        }
        string FormatRam(int ram) { return (ram / 1024.0).ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " Go"; }
        void SaveSettings() {
            try { settings.ramMb = (int)Find<Slider>("RamSlider").Value; settings.closeOnLaunch = Find<CheckBox>("HideOnLaunch").IsChecked == true; PersistSettings(); Log("Paramètres enregistrés : RAM " + FormatRam(settings.ramMb)); MessageBox.Show(Window, "Paramètres enregistrés.", "Aragonite", MessageBoxButton.OK, MessageBoxImage.Information); } catch (Exception ex) { Notify("Enregistrement impossible", ex.Message); }
        }
        void Log(string message) { var box = Find<TextBox>("LogBox"); box.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine); if (box.Text.Length > 80000) box.Text = box.Text.Substring(box.Text.Length - 60000); box.ScrollToEnd(); }
        void Notify(string title, string detail) { Set("ProgressDetail", title); Set("Notice", detail); Log(title + " : " + detail); }
        void SetProgress(string detail, double? percent) { Set("ProgressDetail", detail); var bar = Find<ProgressBar>("Progress"); bar.IsIndeterminate = !percent.HasValue; bar.Value = percent ?? 0; Set("ProgressValue", percent.HasValue ? Math.Round(percent.Value).ToString() + " %" : "—"); if(playBusy) cinematic.Update(detail,percent); }

        async Task RefreshServer() {
            if (pingBusy) return; pingBusy = true; Find<Button>("RefreshBtn").IsEnabled = false; Set("HeaderStatus", "Actualisation du serveur…");
            Ping ping = await Task.Run(() => PingServer(config.server.host, config.server.port));
            bool online = ping.State == "online"; string state = online ? "Serveur en ligne" : ping.State == "unconfigured" ? "Serveur à configurer" : "Serveur indisponible";
            Set("HeaderStatus", state); var color = Brush(online ? "#55D5A5" : ping.State == "unconfigured" ? "#777487" : "#EE8797"); Find<Ellipse>("HeaderDot").Fill = color; Find<Ellipse>("ServerDot").Fill = color;
            Set("Players", (ping.Online.HasValue ? ping.Online.Value.ToString() : "—") + " / " + (ping.Max.HasValue ? ping.Max.Value.ToString() : "—")); Set("Latency", ping.Milliseconds.HasValue ? ping.Milliseconds.Value + " ms" : "— ms"); Find<ProgressBar>("Capacity").Value = ping.Online.HasValue && ping.Max > 0 ? Math.Min(100.0, 100.0 * ping.Online.Value / ping.Max.Value) : 0;
            if (previousServerState != ping.State) { Log(state); previousServerState = ping.State; }
            Find<Button>("RefreshBtn").IsEnabled = true; pingBusy = false;
        }
        static void WriteVarInt(Stream stream, int value) { uint n = unchecked((uint)value); do { byte b = (byte)(n & 127); n >>= 7; stream.WriteByte((byte)(b | (n != 0 ? 128 : 0))); } while (n != 0); }
        static int ReadVarInt(Stream stream) { int value = 0; for (int i = 0; i < 5; i++) { int b = stream.ReadByte(); if (b < 0) throw new EndOfStreamException(); value |= (b & 127) << (7 * i); if ((b & 128) == 0) return value; } throw new IOException("VarInt invalide"); }
        static void SendPacket(Stream dest, byte[] bytes) { WriteVarInt(dest, bytes.Length); dest.Write(bytes, 0, bytes.Length); }
        static byte[] ReadBytes(Stream source, int count) { if (count < 0 || count > 1024 * 1024) throw new IOException("Paquet invalide"); byte[] data = new byte[count]; int offset = 0; while (offset < count) { int read = source.Read(data, offset, count - offset); if (read == 0) throw new EndOfStreamException(); offset += read; } return data; }
        static List<ServerEndpoint> ResolveSrv(string host) {
            var results = new List<ServerEndpoint>(); IntPtr records = IntPtr.Zero;
            try {
                if (DnsQuery("_minecraft._tcp." + host.TrimEnd('.'), 33, 0, IntPtr.Zero, out records, IntPtr.Zero) != 0 || records == IntPtr.Zero) return results;
                IntPtr current = records;
                for (int i = 0; current != IntPtr.Zero && i < 64; i++) {
                    var header = (DnsRecordHeader)Marshal.PtrToStructure(current, typeof(DnsRecordHeader));
                    if (header.Type == 33) {
                        IntPtr dataAddress = IntPtr.Add(current, Marshal.SizeOf(typeof(DnsRecordHeader)));
                        var data = (DnsSrvData)Marshal.PtrToStructure(dataAddress, typeof(DnsSrvData));
                        string target = Marshal.PtrToStringUni(data.Target);
                        if (!String.IsNullOrWhiteSpace(target) && data.Port > 0) results.Add(new ServerEndpoint { Host = target.TrimEnd('.'), Port = data.Port, Priority = data.Priority });
                    }
                    current = header.Next;
                }
            }
            finally { if (records != IntPtr.Zero) DnsRecordListFree(records, 1); }
            return results;
        }
        static ServerEndpoint SelectSrvEndpoint(IEnumerable<ServerEndpoint> records) { return records.OrderBy(record => record.Priority).FirstOrDefault(); }
        public static Ping PingServer(string host, int port) {
            if (String.IsNullOrWhiteSpace(host)) return new Ping { State = "unconfigured" };
            try {
                string connectHost = host; int connectPort = port; IPAddress parsedAddress;
                if (port == 25565 && !IPAddress.TryParse(host, out parsedAddress)) {
                    var endpoint = SelectSrvEndpoint(ResolveSrv(host));
                    if (endpoint != null) { connectHost = endpoint.Host; connectPort = endpoint.Port; }
                }
                var clock = Stopwatch.StartNew(); using (var client = new TcpClient()) {
                    var connect = client.ConnectAsync(connectHost, connectPort); if (!connect.Wait(4000) || !client.Connected) return new Ping { State = "offline" };
                    client.ReceiveTimeout = 4000; client.SendTimeout = 4000; using (var socket = client.GetStream()) using (var handshake = new MemoryStream()) {
                        byte[] address = Encoding.UTF8.GetBytes(host); WriteVarInt(handshake, 0); WriteVarInt(handshake, 47); WriteVarInt(handshake, address.Length); handshake.Write(address, 0, address.Length); handshake.WriteByte((byte)(port >> 8)); handshake.WriteByte((byte)(port & 255)); WriteVarInt(handshake, 1);
                        SendPacket(socket, handshake.ToArray()); SendPacket(socket, new byte[] { 0 });
                        using (var body = new MemoryStream(ReadBytes(socket, ReadVarInt(socket)))) {
                            if (ReadVarInt(body) != 0) return new Ping { State = "offline" };
                            string status = Encoding.UTF8.GetString(ReadBytes(body, ReadVarInt(body))); var result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(status); object playerObject;
                            var ping = new Ping { State = "online", Milliseconds = clock.ElapsedMilliseconds };
                            if (result.TryGetValue("players", out playerObject)) { var players = playerObject as Dictionary<string, object>; object value; if (players != null && players.TryGetValue("online", out value) && value is int) ping.Online = (int)value; if (players != null && players.TryGetValue("max", out value) && value is int) ping.Max = (int)value; }
                            return ping;
                        }
                    }
                }
            } catch { return new Ping { State = "offline" }; }
        }
        public static void RunSmokeTests() {
            if (PingServer("", 25565).State != "unconfigured") throw new Exception("Test serveur non configuré échoué.");
            var selectedEndpoint = SelectSrvEndpoint(new[] { new ServerEndpoint { Host = "secondary.example", Port = 25566, Priority = 10 }, new ServerEndpoint { Host = "primary.example", Port = 25565, Priority = 5 } });
            if (selectedEndpoint == null || selectedEndpoint.Host != "primary.example" || selectedEndpoint.Port != 25565) throw new Exception("Test de priorité SRV échoué.");
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            try {
                var serverTask = Task.Run(() => { using (var client = listener.AcceptTcpClient()) using (var stream = client.GetStream()) using (var packet = new MemoryStream()) { client.ReceiveTimeout = 4000; ReadBytes(stream, ReadVarInt(stream)); ReadBytes(stream, ReadVarInt(stream)); var data = Encoding.UTF8.GetBytes("{\"players\":{\"online\":7,\"max\":100}}"); WriteVarInt(packet, 0); WriteVarInt(packet, data.Length); packet.Write(data, 0, data.Length); SendPacket(stream, packet.ToArray()); stream.Flush(); } });
                var result = PingServer("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port); if (result.State != "online" || result.Online != 7 || result.Max != 100) throw new Exception("Test du compteur de joueurs échoué."); serverTask.Wait(2000);
            } finally { listener.Stop(); }
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aragonite-native-test-" + Guid.NewGuid().ToString("N"));
            try { string valid = SafeDestination(root, "mods/test.jar"); File.WriteAllText(valid, "test"); if (!Matches(valid, new ModFile { size = 4, sha256 = Hash(valid) })) throw new Exception("Test d’intégrité échoué."); bool rejected = false; try { SafeDestination(root, "mods/../test.jar"); } catch (IOException) { rejected = true; } if (!rejected) throw new Exception("Test de chemin interdit échoué."); }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
        async Task PlayGame() {
            if (playBusy || modBusy) return;
            playBusy = true; RefreshProfileButtons(); if(discord!=null)discord.Update("Préparation du jeu","Aragonite • "+GameBridge.ServerAddress(config.server));
            var play = Find<Button>("PlayBtn");
            play.IsEnabled = false; play.Content = "PRÉPARATION";
            Find<Button>("ModsBtn").IsEnabled = false;
            cinematic.Show(false,config.minecraft.version,config.minecraft.loaderVersion);
            bool restore = false;
            try {
                GameBridge.Validate(config);
                var launchSettings = new Settings { ramMb = (int)Find<Slider>("RamSlider").Value, javaPath = settings.javaPath, closeOnLaunch = Find<CheckBox>("HideOnLaunch").IsChecked == true };
                Set("Notice", "Préparation de Minecraft " + config.minecraft.version + " et NeoForge " + config.minecraft.loaderVersion + ".");
                SetProgress("Vérification de Java", null);
                Action<string,double?> progress = (name, value) => Window.Dispatcher.Invoke(new Action(() => SetProgress(name, value)));
                string java = await Task.Run(() => GameBridge.EnsureJava(dataDir, config, launchSettings, progress));
                var prepared = await Task.Run(() => NativeMinecraft.Prepare(gameDir,java,config,progress,message=>Window.Dispatcher.Invoke(new Action(()=>Log(message)))));
                if (!String.IsNullOrWhiteSpace(config.manifestUrl)) {
                    SetProgress("Vérification du modpack", null);
                    var result = await Task.Run(() => SyncNative(config.manifestUrl, gameDir, progress));
                    Set("ModpackTitle", "À jour");
                    Set("ModpackDetail", result.Total + " fichiers vérifiés, " + result.Downloaded + " téléchargés.");
                }
                // Launch always uses the local offline profile: no Microsoft account is involved.
                currentSession=OfflineProfile.Create(OfflineUsername());
                Set("Notice","Lancement avec le pseudo "+currentSession.Name+".");
                Log("Pseudo actif : "+currentSession.Name+", UUID : "+currentSession.Id);
                SetProgress("Démarrage de Minecraft", 100);
                string serverAddress = GameBridge.ServerAddress(config.server);
                Set("Notice", "Connexion à "+serverAddress+"…");
                Log("Démarrage natif Minecraft " + config.minecraft.version + " / NeoForge " + config.minecraft.loaderVersion + " vers " + serverAddress);
                using (var process = NativeMinecraft.Launch(prepared,config,launchSettings,currentSession,Log)) {
                    if (process == null) throw new IOException("Impossible de démarrer Minecraft.");
                    SetProgress("Chargement de Minecraft", null);
                    cinematic.BeginLoading();
                    Set("Notice", "Minecraft démarre — chargement du jeu en cours.");
                    play.Content = "CHARGEMENT"; if(discord!=null)discord.Update("Minecraft lancé",serverAddress);
                    if (launchSettings.closeOnLaunch && Window.WindowState != WindowState.Minimized) {
                        restore = true; Window.WindowState = WindowState.Minimized;
                    }
                    await WaitForGameWindow(process, serverAddress);
                    int code = await Task.Run(() => { process.WaitForExit(); return process.ExitCode; });
                    if (code != 0) throw new IOException("Minecraft s'est arrêté (code " + code + "). Consulte aragonite-launch.log dans le dossier du jeu.");
                }
                if (cinematic.Visible) cinematic.Hide();
                SetProgress("Prêt à jouer", 100);
                Set("Notice", "Minecraft s'est fermé. Clique sur Jouer pour relancer.");
                Log("Minecraft s'est fermé.");
            } catch (Exception ex) {
                SetProgress("Lancement interrompu", 0);
                string detail = ex.Message;
                if (ex is AggregateException) detail = ((AggregateException)ex).Flatten().InnerExceptions.First().Message;
                if (ex is WebException) detail = "Téléchargement impossible. Vérifie que le launcher peut accéder aux dépôts officiels Minecraft, NeoForge et Java. Réessaie ensuite.\n\n" + ex.Message;
                Notify("Impossible de lancer Minecraft", detail.Replace("\n", " "));
                if(cinematic.Visible) cinematic.Complete("Lancement interrompu",detail.Replace("\n"," ")+" Tu peux consulter le journal du launcher et réessayer.",true);
                else MessageBox.Show(Window, detail + "\n\nTu peux consulter le journal du launcher et réessayer.", "Aragonite — lancement", MessageBoxButton.OK, MessageBoxImage.Warning);
            } finally {
                if (restore) { Window.WindowState = WindowState.Normal; Window.Activate(); }
                playBusy = false; RefreshProfileButtons(); if(discord!=null)discord.Update("Dans le launcher","Prêt à jouer"); play.Content = "▶   JOUER"; play.IsEnabled = true; Find<Button>("ModsBtn").IsEnabled = true;
            }
        }
        async Task WaitForGameWindow(Process process, string serverAddress) {
            // Keep the loading cinematic visible while Minecraft starts, then reveal
            // the launcher as soon as the game window exists (or after a safe timeout).
            var clock = Stopwatch.StartNew();
            const int minimumMs = 2800, maximumMs = 20000, stepMs = 180;
            bool windowSeen = false;
            while (clock.ElapsedMilliseconds < maximumMs) {
                bool exited = false;
                try { exited = process.HasExited; } catch { exited = true; }
                if (exited) return;
                if (clock.ElapsedMilliseconds >= minimumMs) {
                    try { process.Refresh(); if (process.MainWindowHandle != IntPtr.Zero) { windowSeen = true; break; } } catch { }
                }
                await Task.Delay(stepMs);
            }
            bool stillRunning = true;
            try { stillRunning = !process.HasExited; } catch { }
            if (!stillRunning) return;
            if (cinematic.IsLoading) cinematic.Hide();
            Find<Button>("PlayBtn").Content = "EN COURS";
            SetProgress("Minecraft en cours", null);
            Set("Notice", "Minecraft est lancé. Bon jeu sur " + serverAddress + " !");
            Log(windowSeen ? "Fenêtre Minecraft détectée, le launcher est prêt." : "Minecraft est en cours de démarrage.");
        }
        async Task SyncMods() {
            if (modBusy || playBusy) return;
            if (String.IsNullOrWhiteSpace(config.manifestUrl)) { Notify("Modpack à configurer", "Les mods seront disponibles dès leur publication sur GitHub."); return; }
            modBusy = true; RefreshProfileButtons(); Find<Button>("ModsBtn").IsEnabled = false; Find<Button>("PlayBtn").IsEnabled = false; SetProgress("Vérification du modpack", null);
            try { var result = await Task.Run(() => SyncNative(config.manifestUrl, gameDir, (name, value) => Window.Dispatcher.Invoke(new Action(() => SetProgress(name, value))))); SetProgress("Modpack à jour", 100); Set("ModpackTitle", "À jour"); Set("ModpackDetail", result.Total + " fichiers vérifiés, " + result.Downloaded + " téléchargés."); Set("Notice", "La synchronisation du modpack a terminé avec succès."); Log("Modpack synchronisé."); }
            catch (Exception ex) { SetProgress("Synchronisation interrompue", 0); Notify("Échec de la synchronisation", ex.Message); }
            finally { modBusy = false; RefreshProfileButtons(); Find<Button>("ModsBtn").IsEnabled = true; Find<Button>("PlayBtn").IsEnabled = true; }
        }
        async Task CheckUpdates() {
            if (String.IsNullOrWhiteSpace(config.githubRepository)) { Notify("Mises à jour", "Le dépôt GitHub du launcher n’est pas encore renseigné."); return; }
            if (!Regex.IsMatch(config.githubRepository, @"^[\w.-]+/[\w.-]+$")) { Notify("Mises à jour", "Dépôt GitHub invalide."); return; }
            Find<Button>("UpdatesBtn").IsEnabled = false; Set("UpdateDetail", "Recherche de versions…");
            try { string tag = await Task.Run(() => { var request = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + config.githubRepository + "/releases/latest"); request.UserAgent = "AragoniteLauncher/0.6.0"; request.Timeout = 15000; using (var response = request.GetResponse()) using (var reader = new StreamReader(response.GetResponseStream())) { var item = json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd()); return Convert.ToString(item["tag_name"]); } }); Set("UpdateDetail", "Dernière version : " + tag); Notify("Version GitHub vérifiée", "Dernière release : " + tag + ". L'installation automatique sera raccordée à la version de distribution."); }
            catch { Set("UpdateDetail", "Vérification indisponible."); Notify("Mises à jour", "Impossible de joindre GitHub Releases."); }
            finally { Find<Button>("UpdatesBtn").IsEnabled = true; }
        }
        static Uri Https(string url) { Uri uri; if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps || !String.IsNullOrEmpty(uri.UserInfo)) throw new IOException("URL HTTPS requise."); return uri; }
        static HttpWebResponse Fetch(string url) { var request = (HttpWebRequest)WebRequest.Create(Https(url)); request.UserAgent = "AragoniteLauncher/0.6.0"; request.Timeout = 30000; request.ReadWriteTimeout = 45000; var response = (HttpWebResponse)request.GetResponse(); if (response.ResponseUri.Scheme != Uri.UriSchemeHttps) { response.Close(); throw new IOException("Redirection non sécurisée."); } return response; }
        static string Hash(string file) { using (var sha = SHA256.Create()) using (var stream = File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }
        static bool Matches(string file, ModFile spec) { return File.Exists(file) && new FileInfo(file).Length == spec.size && String.Equals(Hash(file), spec.sha256, StringComparison.OrdinalIgnoreCase); }
        static string SafeDestination(string root, string filename) {
            if (String.IsNullOrEmpty(filename) || filename.Contains("\\") || filename.Contains(":")) throw new IOException("Chemin de mod invalide.");
            string[] parts = filename.Split('/'); if (parts.Length < 2 || !new [] { "mods", "config", "resourcepacks", "shaderpacks" }.Contains(parts[0])) throw new IOException("Dossier de mod non autorisé.");
            string current = root; Directory.CreateDirectory(root); if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException("Dossier du jeu redirigé.");
            for (int i = 0; i < parts.Length; i++) { string part = parts[i]; if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(part, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", RegexOptions.IgnoreCase)) throw new IOException("Chemin de mod interdit."); current = System.IO.Path.Combine(current, part); if (i < parts.Length - 1) Directory.CreateDirectory(current); if ((Directory.Exists(current) || File.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("Lien de fichier non autorisé."); }
            return current;
        }
        static SyncResult SyncNative(string url, string root, Action<string,double?> progress) {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }; Manifest manifest;
            using (var response = Fetch(url)) using (var reader = new StreamReader(response.GetResponseStream())) manifest = serializer.Deserialize<Manifest>(reader.ReadToEnd());
            if (manifest == null || manifest.schemaVersion != 1 || manifest.files == null) throw new IOException("Manifeste invalide.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var pending = new List<ModFile>(); long total = 0;
            foreach (var spec in manifest.files) { if (spec == null || !seen.Add(spec.path) || !Regex.IsMatch(spec.sha256 ?? "", "^[a-fA-F0-9]{64}$") || spec.size < 0) throw new IOException("Entrée du manifeste invalide."); Https(spec.url); string dest = SafeDestination(root, spec.path); if (!Matches(dest, spec)) { pending.Add(spec); checked { total += spec.size; } } }
            long done = 0;
            foreach (var spec in pending) { string dest = SafeDestination(root, spec.path), temporary = dest + "." + Guid.NewGuid().ToString("N") + ".part"; try { progress(spec.path, total > 0 ? 100.0 * done / total : 100); long written = 0; using (var response = Fetch(spec.url)) using (var input = response.GetResponseStream()) using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write)) { var buffer = new byte[65536]; int bytes; while ((bytes = input.Read(buffer, 0, buffer.Length)) > 0) { written += bytes; if (written > spec.size) throw new IOException("Taille inattendue : " + spec.path); output.Write(buffer, 0, bytes); progress(spec.path, total > 0 ? 100.0 * (done + written) / total : 100); } } if (!Matches(temporary, spec)) throw new IOException("Intégrité SHA-256 invalide : " + spec.path); if (File.Exists(dest)) File.Replace(temporary, dest, null); else File.Move(temporary, dest); done += spec.size; } finally { if (File.Exists(temporary)) File.Delete(temporary); } }
            string history = System.IO.Path.Combine(root, ".aragonite-manifest.json"); if (File.Exists(history)) { try { var previous = serializer.Deserialize<Manifest>(File.ReadAllText(history)); if (previous != null && previous.files != null) foreach (var spec in previous.files) if (!seen.Contains(spec.path)) { var dest = SafeDestination(root, spec.path); if (Matches(dest, spec)) File.Delete(dest); } } catch {} }
            Directory.CreateDirectory(root); File.WriteAllText(history, serializer.Serialize(manifest)); return new SyncResult { Total = manifest.files.Count, Downloaded = pending.Count };
        }
        [StructLayout(LayoutKind.Sequential)] struct MemoryStatus { public uint Length, Load; public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        static double PhysicalMemoryMb() { var status = new MemoryStatus(); status.Length = (uint)Marshal.SizeOf(status); return GlobalMemoryStatusEx(ref status) ? status.TotalPhysical / 1024.0 / 1024.0 : 8192; }
    }

    // Lightweight vector atmosphere: slow aurora glows and drifting crystal motes.
    // Rendered on the UI thread at ~30 fps; animations are disabled with reduced motion.
    internal sealed class AmbientField : FrameworkElement {
        struct Mote { public double X, Y, Speed, Size, Phase; public Geometry Shape; public int Tone; }
        readonly List<Mote> motes = new List<Mote>();
        readonly bool overlay;
        readonly RadialGradientBrush glowA, glowB, glowC;
        readonly SolidColorBrush[] tones;
        public double Time;
        public AmbientField(bool overlay, int count, int seed) {
            this.overlay = overlay; IsHitTestVisible = false; Focusable = false;
            glowA = Glow(119, 92, 255, 0x3D, 0x1E);
            glowB = Glow(95, 196, 255, 0x30, 0x17);
            glowC = Glow(185, 111, 255, 0x2A, 0x12);
            tones = new[] { Solid("#E9DEFF"), Solid("#A5E6FF"), Solid("#BE9BFF") };
            var random = new Random(seed);
            for (int i = 0; i < count; i++) {
                var m = new Mote {
                    X = random.NextDouble(), Y = random.NextDouble(),
                    Speed = overlay ? 0.012 + random.NextDouble() * 0.026 : 0.006 + random.NextDouble() * 0.015,
                    Size = overlay ? 0.9 + random.NextDouble() * 2.3 : 1.1 + random.NextDouble() * 3.0,
                    Phase = random.NextDouble() * Math.PI * 2, Tone = random.Next(0, 3)
                };
                if (overlay && m.X < 0.46 && random.NextDouble() < 0.72) m.X = 0.46 + random.NextDouble() * 0.54;
                if (i % 5 == 0) {
                    double s = m.Size * 1.9;
                    var shape = new StreamGeometry();
                    using (var context = shape.Open()) {
                        context.BeginFigure(new Point(0, -s), true, true);
                        context.LineTo(new Point(s * 0.62, 0), true, false);
                        context.LineTo(new Point(0, s), true, false);
                        context.LineTo(new Point(-s * 0.62, 0), true, false);
                    }
                    shape.Freeze(); m.Shape = shape;
                }
                motes.Add(m);
            }
        }
        static SolidColorBrush Solid(string value) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); brush.Freeze(); return brush; }
        static RadialGradientBrush Glow(byte r, byte g, byte b, byte center, byte mid) {
            var brush = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(center, r, g, b), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(mid, r, g, b), 0.46));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, r, g, b), 1));
            brush.Freeze(); return brush;
        }
        protected override void OnRender(DrawingContext dc) {
            base.OnRender(dc);
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double t = Time;
            if (!overlay) {
                dc.DrawEllipse(glowA, null, new Point(w * (0.80 + 0.06 * Math.Sin(t * 0.11)), h * (0.22 + 0.07 * Math.Cos(t * 0.09))), w * 0.36, h * 0.42);
                dc.DrawEllipse(glowB, null, new Point(w * (0.12 + 0.05 * Math.Cos(t * 0.12)), h * (0.88 + 0.04 * Math.Sin(t * 0.10))), w * 0.30, h * 0.34);
                dc.DrawEllipse(glowC, null, new Point(w * (0.46 + 0.08 * Math.Sin(t * 0.07 + 1.2)), h * (0.52 + 0.10 * Math.Cos(t * 0.08 + 0.5))), w * 0.24, h * 0.26);
            }
            for (int i = 0; i < motes.Count; i++) {
                var m = motes[i];
                double y = (m.Y - t * m.Speed) % 1.0; if (y < 0) y += 1;
                double x = m.X + Math.Sin(t * 0.32 + m.Phase) * 0.018;
                if (x < 0) x = 0; else if (x > 1) x = 1;
                double twinkle = 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(t * (0.9 + (m.Phase % 0.9)) + m.Phase));
                double alpha = (overlay ? 0.78 : 0.5) * twinkle;
                if (overlay && m.X < 0.45) alpha *= 0.55;
                var center = new Point(x * w, y * h);
                Brush brush = tones[m.Tone];
                dc.PushOpacity(alpha);
                if (m.Shape != null) {
                    dc.PushTransform(new TranslateTransform(center.X, center.Y));
                    dc.DrawGeometry(brush, null, m.Shape);
                    dc.Pop();
                } else {
                    dc.DrawEllipse(brush, null, center, m.Size, m.Size);
                }
                dc.Pop();
            }
        }
    }
}


