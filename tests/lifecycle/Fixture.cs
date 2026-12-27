using System;
using System.Collections.Generic;
using System.IO;
using Fixture;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

// Only the test assembly contains this type. All external effects end here.
public static partial class Lifecycle
{
    const string Key = "2 vrserver=10/639000000000000010 vrcompositor=20/639000000000000020 vrmonitor=30/639000000000000030";
    static readonly List<string> Calls = new List<string>();
    static string scenario;
    static int closed, checks;
    public static string Error;
    public static string Run(string test, string[] args)
    {
        scenario = test;
        Calls.Clear();
        closed = checks = 0;
        Error = "";
        FakeProcess.Reset("");
        int status = Main(args);
        if (checks == 0 && (FakeProcess.Created != 0 || FakeProcess.Queries.Count != 0))
            throw new Exception("Unexpected readiness observation");
        return status + " " + String.Join(" ", Calls);
    }

    static void Record(string call)
    {
        Calls.Add(call);
        if (scenario == "fail-" + call) throw new IOException(call);
    }
    static void Report(object owner, Exception error)
    {
        Error = error.ToString();
        Record(error is SteamVRNotReady ? "warning" : "error");
    }
    static class Console
    {
        public static class Error
        {
            public static void WriteLine(Exception error) { Lifecycle.Error = error.ToString(); Record("stderr"); }
        }
    }
    sealed class Mutex : IDisposable
    {
        public Mutex(bool owned, string name) { Record("mutex"); }
        public bool WaitOne(int timeout)
        {
            Record("lock");
            if (scenario == "abandoned") throw new System.Threading.AbandonedMutexException();
            return timeout == 0 && scenario != "duplicate";
        }
        public void Dispose() { Record("unlock"); }
    }
    static class Environment
    {
        public enum SpecialFolder { ApplicationData }
        public static string GetFolderPath(SpecialFolder folder) { return @"X:\Roaming"; }
    }
    static class Registry
    {
        public static object GetValue(string key, string name, object fallback) { return null; }
    }
    static class File
    {
        public static bool Exists(string path) { return path == @"X:\Stock\Shelter.exe"; }
        public static string ReadAllText(string path) { throw new InvalidOperationException("Unexpected VDF read"); }
    }
    static string Browse() { Record("browse"); return scenario == "cancel" ? null : @"X:\Stock"; }
    static string Profile(string root, string original)
    {
        if (root != Portable.Root || original != @"X:\Roaming\Might and Delight\Shelter\save.grt")
            throw new Exception("Bad import path");
        Record("profile");
        return @"X:\VR\Profile";
    }
    static string Session() { Record("session"); return @"X:\VR\Session"; }

    static class Portable
    {
        public const string Root = @"X:\VR", Game = @"X:\VR\Game";
        public static string Location(string path) { Record(path == Root ? "root" : "source"); return path; }
        public static void Plain(string path) { throw new InvalidOperationException("Unexpected library lookup"); }
        public static string PreviousSource()
        {
            Record("discover");
            return scenario == "cancel" || scenario == "select" ? null : @"X:\Stock";
        }
        public static void Install(string path)
        {
            if (path != @"X:\Stock") throw new Exception("Bad source");
            Record("install");
        }
        public static void Uninstall() { Record("remove"); }
        public static string CheckRuntime(string expected)
        {
            bool first = ++checks == 1;
            Record(first ? "ready" : "recheck");
            if (expected != (first ? "" : Key)) throw new Exception("Bad expected identity");
            string fault = first ? (scenario == "initial" ? "enumerate" : "") :
                (scenario == "restart" ? "restart" : scenario == "lost" ? "exited" : "");
            if (first && scenario == "denied") fault = "start";
            if (!first && scenario == "recheck-denied") fault = "session";
            if (!first && scenario == "recheck-enumeration") fault = "enumerate";
            FakeProcess.Reset(fault);
            try
            {
                string identity = Production.CheckRuntime(expected);
                if (scenario == "empty" && first) return "";
                if (scenario == "mismatch" && !first) return "different";
                return identity;
            }
            finally
            {
                if (FakeProcess.Created != FakeProcess.Disposed) Record("leaked");
                bool failed = fault == "enumerate";
                string names = failed ? "vrserver vrcompositor vrmonitor" :
                    "vrserver vrcompositor vrmonitor ShelterVRG2B";
                if (String.Join(" ", FakeProcess.Queries) != names || FakeProcess.Created != (failed ? 3 : 4))
                    Record("unexpected-query");
            }
        }
    }
    sealed class Process : IDisposable
    {
        readonly bool child;
        Process(bool launched) { child = launched; }
        public static Process[] GetProcessesByName(string name)
        {
            if (name != "Shelter") throw new Exception("Bad process name");
            Record("closed");
            closed++;
            if (scenario == "busy" || (scenario == "race" && closed == 2))
                return new[] { new Process(false), new Process(false) };
            return new Process[0];
        }
        public static Process Start(ProcessStartInfo info)
        {
            var env = info.EnvironmentVariables;
            if (info.UseShellExecute || info.WorkingDirectory != Portable.Game ||
                info.FileName != @"X:\VR\Game\Shelter.exe" || env["SHELTERVR_G3_ID"] != Key ||
                env["SHELTERVR_G4_SAVE"] != @"X:\VR\Profile" || env["SHELTERVR_G3_RUN"] != @"X:\VR\Session" ||
                env["SHELTERVR_G3_LOADER"] != @"X:\VR\Game\VR\openvr_api.dll" ||
                env["SHELTERVR_G3_PLUGIN"] != @"X:\VR\Game\Shelter_Data\Plugins\ShelterVRG3.dll")
                throw new Exception("Launch parameters changed");
            Record("start");
            return new Process(true);
        }
        public int Id { get { return 123; } }
        public void WaitForExit() { Record("wait"); }
        public int ExitCode { get { Record("exit"); return scenario == "nonzero" ? 7 : 0; } }
        public void Dispose() { Record(child ? "dispose" : "release"); }
    }
    static class ShelterWindowHandoffV2
    {
        public static string Capture() { Record("capture"); return "ticket"; }
        public static void Grant(string ticket, int id)
        {
            if (ticket != "ticket" || id != 123) throw new Exception("Wrong focus target");
            Record("grant");
        }
        public static void Handoff(string ticket, Process child)
        {
            Record("handoff");
            if (scenario == "early") throw new InvalidOperationException();
        }
    }
    // Synthetic click harness for the original maintenance delegate.
    sealed class Widget
    {
        public bool UseWaitCursor, IsDisposed;
        public string Text;
        public void Refresh() { Record("refresh"); }
        public void Close() { IsDisposed = true; Record("close"); }
    }
    enum MessageBoxButtons { OKCancel }
    enum MessageBoxIcon { Question }
    enum MessageBoxDefaultButton { Button2 }
    enum DialogResult { OK, Cancel }
    static class MessageBox
    {
        public static DialogResult Show(params object[] args)
        {
            Record("confirm");
            return scenario == "decline" ? DialogResult.Cancel : DialogResult.OK;
        }
    }
}
