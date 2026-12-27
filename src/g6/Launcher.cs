using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]
[assembly: System.Reflection.AssemblyProduct("ShelterVR")]

internal static class Launcher
{
    internal static string[] Libraries(string vdf)
    {
        return Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)
            .Cast<Match>().Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).ToArray();
    }

    static string Discover()
    {
        try {
            string prior = Portable.PreviousSource();
            if (!String.IsNullOrEmpty(prior) && File.Exists(Path.Combine(Portable.Location(prior),"Shelter.exe"))) return prior;
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
            if (String.IsNullOrEmpty(steam)) return "";
            steam = Portable.Location(steam.Replace('/','\\'));
            string list = Path.Combine(steam,@"steamapps\libraryfolders.vdf");
            Portable.Plain(list);
            var roots = new[]{steam}.Concat(File.Exists(list) ? Libraries(File.ReadAllText(list)) : new string[0]);
            foreach (string root in roots) {
                string library = Path.Combine(Portable.Location(root),"steamapps");
                string game = Path.Combine(library,@"common\Shelter");
                if (File.Exists(Path.Combine(library,"appmanifest_244710.acf")) &&
                    File.Exists(Path.Combine(game,"Shelter.exe"))) return game;
            }
        } catch (Exception) { /* Manual selection still requires the full stock manifest. */ }
        return "";
    }

    static void Closed()
    {
        var games = Process.GetProcessesByName("Shelter");
        foreach (var p in games) p.Dispose();
        if (games.Length != 0) throw new IOException("Close Shelter before continuing.");
    }

    internal static string Profile(string root, string stockSave)
    {
        string profile = Path.Combine(root,"Profile");
        Portable.Plain(profile);
        if (!Directory.Exists(profile)) {
            string stage = Path.Combine(root,".profile-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            Portable.Plain(stockSave);
            if (File.Exists(stockSave)) {
                string dest = Path.Combine(stage,"save.grt");
                File.Copy(stockSave,dest);
                if (Portable.Hash(dest) != Portable.Hash(stockSave)) throw new IOException("Save changed during import. Close Shelter and retry.");
            }
            Directory.Move(stage,profile);
        }
        foreach (string leaf in new[]{"save.grt","settings.txt","settings.txt.tmp"}) {
            string path = Path.Combine(profile,leaf);
            Portable.Plain(path);
            if (Directory.Exists(path)) throw new IOException("Unexpected directory: "+path);
        }
        return profile;
    }

    // The qualified client requires a fresh native log. Reuse a bounded, separate
    // location and never rotate a profile or unknown user file.
    static string Session()
    {
        string dir = Path.Combine(Portable.Root,"Session");
        Portable.Plain(dir);
        string marker = Path.Combine(dir,".sheltervr-session");
        Portable.Plain(marker);
        if (!Directory.Exists(dir)) {
            Directory.CreateDirectory(dir);
            File.WriteAllText(marker,"ShelterVR v1");
        }
        if (!File.Exists(marker) || File.ReadAllText(marker)!="ShelterVR v1")
            throw new IOException("Move the existing Session folder aside and try again.");
        string path=Path.Combine(dir,"native.log");
        Portable.Plain(path);
        File.Delete(path);
        return dir;
    }

    internal static ProcessStartInfo StartInfo(string game, string profile, string logs, string identity)
    {
        var start = new ProcessStartInfo(Path.Combine(game,"Shelter.exe"),
            "-force-opengl -screen-fullscreen 0 -screen-width 1920 -screen-height 1080");
        start.UseShellExecute=false;
        start.WorkingDirectory=game;
        var env=start.EnvironmentVariables;
        foreach (string key in env.Keys.Cast<string>().ToArray())
            if (key.StartsWith("SHELTERVR_",StringComparison.OrdinalIgnoreCase)) env.Remove(key);
        foreach (string key in new[]{"G4","HILLSIDE","FIRE_FRONT","MEADOW","FINAL_FOREST","RIVER_SCENE","RIVER_FOAM",
            "NIGHT_COVER","NIGHT_VERTEX","NIGHT_RANGE","NIGHT_TREES","NIGHT_SCENERY","STREAM_GEOMETRY",
            "PACKED_FOAM","G3_NATIVE_VISIBILITY"}) env["SHELTERVR_"+key]="1";
        foreach (string key in new[]{"DRAW_TRACE","AUDIO_TRACE","ROLL_PREVIEW","G4_TRANSFER_TRIAL","G3_FOREST","G3_MOTION_CONTROL",
            "G3_VIEWS","G3_MESH_PROOF","G3_NO_WALL_BATCH","G3_WALL_ONLY"}) env["SHELTERVR_"+key]="0";
        env["SHELTERVR_G3_SCALE"]="100";
        env["SHELTERVR_G3_FOCUS"]="observe";
        env["SHELTERVR_G3_ID"]=identity;
        env["SHELTERVR_G3_RUN"]=logs;
        env["SHELTERVR_G4_SAVE"]=profile;
        env["SHELTERVR_G3_PLUGIN"]=Path.Combine(game,@"Shelter_Data\Plugins\ShelterVRG3.dll");
        env["SHELTERVR_G3_LOADER"]=Path.Combine(game,@"VR\openvr_api.dll");
        return start;
    }

    sealed class SteamVRNotReady : Exception
    {
        internal SteamVRNotReady(Exception cause)
            : base("Please start SteamVR and make sure your headset is connected and ready to use.\n\nThen try launching ShelterVR again.", cause) {}
    }

    static void Report(IWin32Window owner, Exception error)
    {
        // Keep the full cause available through redirected stderr, out of the dialog.
        Console.Error.WriteLine(error);
        bool warning=error is SteamVRNotReady;
        string message=error.Message;
        if (error is UnauthorizedAccessException)
            message="ShelterVR needs access to its files. Extract the ZIP to a writable local folder outside Steam and Program Files.";
        else if (error is FileLoadException || error is FileNotFoundException || error is BadImageFormatException)
            message="ShelterVR could not load a required file. Extract the entire ZIP again and check that Windows PowerShell 5.1 and .NET Framework are available.";
        MessageBox.Show(owner,message,warning ? "SteamVR is not ready" : "ShelterVR",
            MessageBoxButtons.OK,warning ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
    }

    static string Ready(string identity)
    {
        try { return Portable.CheckRuntime(identity); }
        catch (Exception e) { throw new SteamVRNotReady(e); }
    }
    static string Browse()
    {
        using (var dialog=new FolderBrowserDialog {
            Description="Select the original Steam folder containing Shelter.exe (Shelter > Manage > Browse local files).",
            ShowNewFolderButton=false })
            return dialog.ShowDialog()==DialogResult.OK ? dialog.SelectedPath : null;
    }

    static ProcessStartInfo PrepareStart(string source, string original, string identity)
    {
        Portable.Install(source);
        string profile=Profile(Portable.Root,original);
        return StartInfo(Portable.Game,profile,Session(),identity);
    }

    static void Play()
    {
        Closed();
        string source=Discover();
        if (String.IsNullOrEmpty(source)) source=Browse();
        if (source==null) return;
        string focus=ShelterWindowHandoffV2.Capture();
        string identity=Ready("");
        string original=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                     @"Might and Delight\Shelter\save.grt");
        var start=PrepareStart(source,original,identity);
        Closed();
        if (String.IsNullOrEmpty(identity) || Ready(identity)!=identity)
            throw new SteamVRNotReady(new IOException("SteamVR identity changed during preparation."));
        using (var game=Process.Start(start)) {
            try {
                ShelterWindowHandoffV2.Grant(focus,game.Id);
                ShelterWindowHandoffV2.Handoff(focus,game);
            } catch (InvalidOperationException) { /* The game may have closed. */ }
            game.WaitForExit();
            if (game.ExitCode!=0) throw new IOException("Shelter closed unexpectedly. See the Session folder.");
        }
    }

    static void Manage()
    {
        Application.EnableVisualStyles();
        using (var form=new Form { Text="ShelterVR maintenance", Width=540, Height=224, MaximizeBox=false,
            FormBorderStyle=FormBorderStyle.FixedDialog, StartPosition=FormStartPosition.CenterScreen }) {
            var label=new Label { Left=16, Top=16, Width=480, Text="Original Shelter folder (Steam)" };
            var path=new TextBox { Left=16, Top=40, Width=394, Text=Discover() };
            var browse=new Button { Left=420, Top=38, Width=84, Text="Browse..." };
            var repair=new Button { Left=16, Top=128, Width=162, Height=32, Text="Prepare or repair" };
            var remove=new Button { Left=328, Top=128, Width=176, Height=32, Text="Remove VR copy" };
            const string notice="Your original Steam installation, saved games and VR settings will be preserved.";
            var info=new Label { Left=16, Top=76, Width=488, Height=44, Text=notice };
            form.Controls.AddRange(new Control[]{label,path,browse,info,repair,remove});
            browse.Click+=delegate {
                path.Text=Browse() ?? path.Text;
            };
            EventHandler run=delegate(object sender,EventArgs e) {
                if (sender==remove && MessageBox.Show(form,"Remove only the private VR game copy? Your Profile will be kept.",
                    "ShelterVR",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
                try {
                    form.UseWaitCursor=true;
                    info.Text="Checking files. Please wait...";
                    form.Refresh();
                    Closed();
                    if (sender==remove) Portable.Uninstall();
                    else Portable.Install(path.Text);
                    form.Close();
                } catch (Exception ex) {
                    info.Text=notice;
                    Report(form,ex);
                } finally { if (!form.IsDisposed) form.UseWaitCursor=false; }
            };
            repair.Click+=run; remove.Click+=run;
            Application.Run(form);
        }
    }

    enum Mode { Play, Manage, Install, Remove }
    static Mode Route(string[] args)
    {
        if (args.Length==0) return Mode.Play;
        if (args.Length==1 && args[0]=="--manage") return Mode.Manage;
        if (args.Length==2 && args[0]=="--install") return Mode.Install;
        if (args.Length==1 && args[0]=="--uninstall") return Mode.Remove;
        throw new ArgumentException("Expected --manage, --install <stock folder> or --uninstall.");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            var mode=Route(args);
            Portable.Location(Portable.Root);
            // No invocation with arguments can reach Play or runtime discovery.
            using (var mutex=new Mutex(false,@"Local\ShelterVR-Portable-244710")) {
                try { if (!mutex.WaitOne(0)) throw new IOException("ShelterVR is already running. Wait for it to finish or close the game first."); }
                catch (AbandonedMutexException) {}
                if (mode==Mode.Play) Play();
                else if (mode==Mode.Manage) Manage();
                else {
                    Closed();
                    if (mode==Mode.Install) Portable.Install(args[1]);
                    else Portable.Uninstall();
                }
            }
            return 0;
        } catch (Exception e) {
            if (args.Length==0 || args[0]=="--manage") Report(null,e);
            else Console.Error.WriteLine(e);
            return 1;
        }
    }
}
