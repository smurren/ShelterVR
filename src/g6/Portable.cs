using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management.Automation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

internal static class Portable
{
    internal static readonly string Root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    internal static readonly string Game = Path.Combine(Root, "Game");
    // Match the existing private build path contract of the audio and bounds transforms.
    internal static readonly string Work = Path.Combine(Root, "build-81e4af374cbd4454852918ac353f5f67");
    internal static readonly string Previous = Path.Combine(Root, ".ShelterVR.previous");
    const string Marker = ".sheltervr-ready", WorkMarker = ".sheltervr-stage";
    const string Owner = "ShelterVR local copy v1";
    static readonly Dictionary<string,string> Stock = Manifest("stock"), Ready = Manifest("prepared");
    static readonly string Version = Digest(Resource("prepared"));
    static readonly string[] Logs = { @"Shelter_Data\output_log.txt", @"Shelter_Data\sheltervr-g3.log" };

    internal static byte[] Resource(string name)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var data = new MemoryStream()) {
            if (stream == null) throw new InvalidDataException("Incomplete launcher. Extract a fresh copy.");
            stream.CopyTo(data);
            return data.ToArray();
        }
    }
    static string Text(string name) { return Encoding.UTF8.GetString(Resource(name)).TrimStart('\uFEFF'); }
    static Dictionary<string,string> Manifest(string name)
    {
        return Text(name).Split(new[]{'\r','\n'}, StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(row => row.Substring(65).Replace('/','\\'), row => row.Substring(0,64), StringComparer.OrdinalIgnoreCase);
    }
    static string Digest(byte[] b)
    {
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(b)).Replace("-", "");
    }
    internal static string Hash(string file)
    {
        using (var hash = SHA256.Create())
        using (var stream = File.OpenRead(file))
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
    }
    // Paths enter as values only. All instructions come from the executable.
    internal static string RunScript(string instructions, string argument)
    {
        using (var shell = PowerShell.Create()) {
            shell.AddScript(instructions).AddArgument(argument);
            var output = shell.Invoke();
            if (shell.HadErrors) throw new InvalidDataException(shell.Streams.Error[0].ToString());
            return output.Count == 0 ? "" : output.Last().ToString();
        }
    }

    internal static string CheckRuntime(string expected)
    {
        return RunScript("param($expectedIdentity)\n$ErrorActionPreference='Stop'\n" +
            Text("readiness") + "\nGet-ReadyIdentity $expectedIdentity", expected);
    }

    internal static void Plain(string path)
    {
        for (var p = new DirectoryInfo(path); p != null; p = p.Parent) {
            try {
                if ((File.GetAttributes(p.FullName) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Choose a local folder without links or junctions. Check " + p.FullName);
            } catch (FileNotFoundException) {} catch (DirectoryNotFoundException) {}
        }
    }

    internal static string Location(string path)
    {
        if (String.IsNullOrWhiteSpace(path) || path.Length < 3 || path[1] != ':' || path[2] != '\\' ||
            path.IndexOf(':', 2) >= 0 || path.StartsWith(@"\\"))
            throw new InvalidDataException("Select the local Shelter folder containing Shelter.exe.");
        string full = Path.GetFullPath(path).TrimEnd('\\');
        if (full.Length < 3 || full.Length > 155 || new DriveInfo(full).DriveType != DriveType.Fixed)
            throw new InvalidDataException("Choose a shorter folder on a local disk, such as C:\\Games\\ShelterVR.");
        Plain(full);
        return full;
    }

    static void Source(string path)
    {
        if ((path+"\\").StartsWith(Root+"\\", StringComparison.OrdinalIgnoreCase) ||
            (Root+"\\").StartsWith(path+"\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Extract ShelterVR outside the game folder. Select the original Steam game as the source.");
        foreach (var item in Stock) {
            var file = Path.Combine(path, item.Key);
            Plain(file);
            if (!File.Exists(file) || Hash(file) != item.Value)
                throw new InvalidDataException("Missing or different stock file: " + item.Key +
                    ". Select unmodified Shelter (2013) Steam build 2429448. Check your installation in Steam.");
        }
    }

    // Inventory before *any* removal. Unknown files and directories stay in place.
    static void Inspect(string root, IEnumerable<string> names)
    {
        Plain(root);
        var files = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in files)
            for (string dir = Path.GetDirectoryName(name); !String.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                dirs.Add(dir);
        var todo = new Stack<string>();
        todo.Push(root);
        while (todo.Count != 0) {
            foreach (var entry in Directory.EnumerateFileSystemEntries(todo.Pop())) {
                var attr = File.GetAttributes(entry);
                bool directory = (attr & FileAttributes.Directory) != 0;
                if ((attr & FileAttributes.ReparsePoint) != 0 ||
                    !(directory ? dirs : files).Contains(entry.Substring(root.Length+1)))
                    throw new InvalidDataException("Unexpected item. Move it somewhere safe before retrying: " + entry);
                if (directory) todo.Push(entry);
            }
        }
    }
    static IEnumerable<string> Payload(bool stage)
    {
        return stage
            ? Ready.Keys.Select(n => @"Shelter\"+n).Concat(new[]{@"Shelter\"+Marker, "loop-managed.dll", "loop-markers.txt"})
            : Ready.Keys.Concat(Logs);
    }
    static string[] Owned(string dir, bool stage)
    {
        Inspect(dir, Payload(stage).Concat(new[]{stage ? WorkMarker : Marker}));
        string mark = Path.Combine(dir, stage ? WorkMarker : Marker);
        if (File.Exists(mark) && new FileInfo(mark).Length < 2048) {
            string[] lines = File.ReadAllLines(mark);
            if (lines.Length == 3 && lines[0] == Owner && lines[1].Length == 64 && lines[1].All(Uri.IsHexDigit)) return lines;
        }
        throw new InvalidDataException("Cannot confirm ownership. Move this folder aside before trying again: " + dir);
    }
    internal static string PreviousSource()
    {
        if (Directory.Exists(Game)) return Owned(Game, false)[2];
        if (Directory.Exists(Previous)) return Owned(Previous, false)[2];
        return null;
    }
    static void Remove(string dir)
    {
        if (dir != Game && dir != Previous && dir != Work) throw new InvalidDataException("Unexpected target.");
        Plain(dir);
        if (!Directory.Exists(dir)) return;
        Owned(dir, dir == Work);
        string mark = Path.Combine(dir, dir == Work ? WorkMarker : Marker);
        // Never remove an extra file added after the inventory.
        var folders = new HashSet<string>();
        foreach (var name in Payload(dir == Work)) {
            string file = Path.Combine(dir,name);
            if (File.Exists(file)) File.Delete(file);
            for (var sub = Path.GetDirectoryName(file); sub != dir; sub = Path.GetDirectoryName(sub))
                folders.Add(sub);
        }
        foreach (var sub in folders.OrderByDescending(d => d.Length))
            if (Directory.Exists(sub)) Directory.Delete(sub);
        File.Delete(mark);
        Directory.Delete(dir);
    }
    static bool Matches(string path)
    {
        foreach (var item in Ready) {
            string file = Path.Combine(path, item.Key);
            if (!File.Exists(file) || Hash(file) != item.Value) return false;
        }
        return true;
    }
    static void Stamp(string dir, string name, string source)
    {
        using (var file = new StreamWriter(new FileStream(Path.Combine(dir,name),FileMode.CreateNew)))
            file.WriteLine(Owner + "\n" + Version + "\n" + source);
    }
    static void Stage(string source)
    {
        Directory.CreateDirectory(Work);
        Stamp(Work, WorkMarker, source);
        string staged = Path.Combine(Work, "Shelter");
        foreach (var item in Ready) {
            string dest = Path.Combine(staged, item.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string hash;
            if (Stock.TryGetValue(item.Key, out hash)) {
                File.Copy(Path.Combine(source,item.Key),dest);
                File.SetAttributes(dest,FileAttributes.Normal);
            } else {
                hash = item.Value;
                var bytes = Resource(item.Key.Replace('\\','/'));
                using (var stream = new FileStream(dest,FileMode.CreateNew)) stream.Write(bytes,0,bytes.Length);
            }
            if (Hash(dest) != hash) throw new InvalidDataException("Copy verification failed for " + item.Key);
        }
        Assembly.Load(Resource("cecil"));
        try { RunScript(Text("prepare"), Work); }
        catch (Exception e) {
            throw new InvalidDataException("ShelterVR could not prepare the VR copy. Check that Windows PowerShell 5.1 is available, then try Prepare or repair again.", e);
        }
        if (!Matches(staged)) throw new InvalidDataException("Locally prepared files differ from the verified release. No upgrade performed.");
        Stamp(staged, Marker, source);
        Owned(staged, false);
    }

    internal static void Install(string source)
    {
        source = Location(source);
        Source(source);
        Plain(Game);
        Plain(Previous);
        if (File.Exists(Game) || File.Exists(Work) || File.Exists(Previous))
            throw new InvalidDataException("A file occupies a setup folder. Move it aside and retry.");
        if (Directory.Exists(Previous)) {
            if (!Directory.Exists(Game)) {
                Owned(Previous,false);
                Directory.Move(Previous,Game);
            } else {
                Owned(Game,false);
                if (!Matches(Game)) throw new InvalidDataException("Two incomplete copies. Keep both folders and extract to a fresh location.");
                Remove(Previous);
            }
        }
        Remove(Work);
        if (Directory.Exists(Game)) {
            string[] stamp = Owned(Game,false);
            if (stamp[1] == Version && stamp[2] == source && Matches(Game)) return;
        }
        if (new DriveInfo(Root).AvailableFreeSpace < 700L*1024*1024)
            throw new IOException("Free at least 700 MiB beside ShelterVR.exe and retry.");
        Stage(source);
        if (Directory.Exists(Game)) Directory.Move(Game,Previous);
        try { Directory.Move(Path.Combine(Work,"Shelter"),Game); }
        catch {
            if (!Directory.Exists(Game) && Directory.Exists(Previous)) Directory.Move(Previous,Game);
            throw;
        }
        Remove(Work);
        Remove(Previous);
    }
    internal static void Uninstall()
    {
        foreach (var path in new[]{Work, Previous, Game}) {
            Plain(path);
            if (File.Exists(path)) throw new InvalidDataException("Move this file aside before removing the VR copy: "+path);
            if (Directory.Exists(path)) Owned(path, path == Work);
        }
        Remove(Work);
        Remove(Previous);
        Remove(Game);
    }
}
