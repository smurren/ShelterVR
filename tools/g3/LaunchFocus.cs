using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text;

public static class ShelterWindowHandoffV2
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { internal uint size, tick; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput data);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint process);
    [DllImport("kernel32.dll")] private static extern uint GetTickCount();

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder text, int size);

    public enum Decision { Wait, Already, Expired, Switching, ForeignOwner, Activate }
    public static Decision Decide(bool recent, bool switching, bool launcherOwns, bool gameOwns, bool ready, bool already)
    {
        if (already) return Decision.Already;
        if (!recent) return Decision.Expired;
        if (switching) return Decision.Switching;
        if (!launcherOwns && !gameOwns) return Decision.ForeignOwner;
        return ready ? Decision.Activate : Decision.Wait;
    }

    // Input timestamps also change on Enter release and mouse motion over
    // the original console. Revoke on an owner switch or active Alt chord.
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private static bool Switching() { return GetAsyncKeyState(0x12) < 0; }

    // A suspended Unity loop cannot run an Update-based focus repair. Watch
    // the exact child from launch until its visible Unity window is eligible.
    public static string Handoff(string snapshot, Process game)
    {
        string[] ticket = snapshot.Split(',');
        if (ticket.Length != 4) return "missing foreground ticket";
        uint start = UInt32.Parse(ticket[3]);
        var name = new StringBuilder(64);
        while (!game.HasExited)
        {
            game.Refresh();
            IntPtr window = game.MainWindowHandle;
            uint owner;
            bool ready = window != IntPtr.Zero && !IsIconic(window) &&
                GetWindowThreadProcessId(window, out owner) != 0 && owner == game.Id &&
                GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "UnityWndClass";
            string[] now = Capture().Split(',');
            if (now.Length != 4) return "no foreground owner";
            Decision decision = Decide(unchecked(GetTickCount() - start) < 25000, Switching(),
                now[0] == ticket[0] && now[1] == ticket[1], now[1] == game.Id.ToString(),
                ready, ready && now[0] == window.ToInt64().ToString());
            if (decision != Decision.Wait)
            {
                bool requested = decision == Decision.Activate &&
                    GetForegroundWindow().ToInt64().ToString()==now[0] && !Switching() && SetForegroundWindow(window);
                return String.Format("decision={0} window={1} before={2} accepted={3} after={4}",
                    decision, window, String.Join(",", now), requested, Capture());
            }
            if (game.WaitForExit(30)) break;
        }
        return "child exited";
    }

    public static string Capture()
    {
        IntPtr window = GetForegroundWindow();
        uint owner;
        LastInput input = new LastInput { size = (uint)Marshal.SizeOf(typeof(LastInput)) };
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out owner) == 0 || !GetLastInputInfo(ref input)) return "";
        return String.Format("{0},{1},{2},{3}", window.ToInt64(), owner, input.tick, GetTickCount());
    }

    public static bool Grant(string snapshot, int pid)
    {
        string[] old = snapshot.Split(',');
        string[] current = Capture().Split(',');
        if (pid <= 0 || old.Length != 4 || current.Length != 4 ||
            old[0] != current[0] || old[1] != current[1] || Switching()) return false;
        return unchecked(GetTickCount() - UInt32.Parse(old[3])) < 12000 && AllowSetForegroundWindow((uint)pid);
    }
}
