using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace ShelterVR.G1B
{
    public static class WindowedDisplay
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public uint Flags;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y,
            int width, int height, uint flags);

        private static int width, height;
        private static int originalWidth, originalHeight;
        private static bool originalFullscreen;
        private static bool pending;
        private static bool reduced;
        private static float deadline, nextCheck;
        private static string workAreaError;

        // This replaces the stock display request at the point where it would otherwise restore fullscreen.
        public static void Apply(int savedWidth, int savedHeight, bool savedFullscreen)
        {
            originalWidth = Screen.width;
            originalHeight = Screen.height;
            originalFullscreen = Screen.fullScreen;
            Rect work = new Rect();
            bool haveWorkArea = false;
            workAreaError = null;
            try { haveWorkArea = TryWorkArea(OwnWindow(), out work); }
            catch (Exception error) { workAreaError = error.GetType().Name + ": " + error.Message; }
            if (haveWorkArea)
                WindowSizing.Fit(work.Width - 64, work.Height - 64, out width, out height);
            else
                WindowSizing.Fit(Screen.currentResolution.width - 96, Screen.currentResolution.height - 96,
                    out width, out height);

            reduced = false;
            Request();
            RecordRequest();
        }

        internal static void RecordRequest()
        {
            Evidence.Write("display-request before={0}x{1} fullscreen={2} requested={3}x{4} fullscreen=False",
                originalWidth, originalHeight, originalFullscreen, width, height);
            if (workAreaError != null)
                Evidence.Write("display-work-area-fallback {0}", workAreaError);
        }

        private static void Request()
        {
            if (Screen.fullScreen || Screen.width != width || Screen.height != height)
                Screen.SetResolution(width, height, false);
            pending = true;
            nextCheck = Time.realtimeSinceStartup + 0.25f;
            deadline = Time.realtimeSinceStartup + 5f;
        }

        internal static void Observe()
        {
            try { ObserveWindow(); }
            catch (Exception error)
            {
                pending = false;
                Evidence.Write("display-observation-failed {0}: {1}", error.GetType().Name, error.Message);
            }
        }

        private static void ObserveWindow()
        {
            if (!pending || Time.realtimeSinceStartup < nextCheck)
                return;
            nextCheck = Time.realtimeSinceStartup + 0.25f;

            // SetResolution applies later in Unity's frame loop. Wait for the actual state.
            if (Screen.fullScreen || Screen.width != width || Screen.height != height)
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    Evidence.Write("display-unsettled actual={0}x{1} fullscreen={2}", Screen.width, Screen.height,
                        Screen.fullScreen);
                    pending = false;
                }
                return;
            }

            IntPtr window = OwnWindow();
            Rect work, bounds;
            if (window == IntPtr.Zero || !TryWorkArea(window, out work) || !GetWindowRect(window, out bounds))
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    Evidence.Write("display-window-unavailable actual={0}x{1} fullscreen={2}",
                        Screen.width, Screen.height, Screen.fullScreen);
                    pending = false;
                }
                return;
            }

            if ((bounds.Width > work.Width || bounds.Height > work.Height) && !reduced &&
                bounds.Width > 0 && bounds.Height > 0)
            {
                // Account for the actual frame size and DPI mapping with one bounded smaller request.
                int availableWidth = (int)((long)width * Math.Max(1, work.Width - 32) / bounds.Width);
                int availableHeight = (int)((long)height * Math.Max(1, work.Height - 32) / bounds.Height);
                WindowSizing.Fit(Math.Min(width, availableWidth), Math.Min(height, availableHeight),
                    out width, out height);
                reduced = true;
                Evidence.Write("display-size-fallback requested={0}x{1}", width, height);
                Request();
                return;
            }

            pending = false;
            if (bounds.Width <= work.Width && bounds.Height <= work.Height)
            {
                int x = WindowSizing.ContainedOrigin(bounds.Left, bounds.Width, work.Left, work.Right);
                int y = WindowSizing.ContainedOrigin(bounds.Top, bounds.Height, work.Top, work.Bottom);
                if (x != bounds.Left || y != bounds.Top)
                    SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
            }
            if (!GetWindowRect(window, out bounds))
            {
                Evidence.Write("display-window-query-failed");
                return;
            }
            bool contained = bounds.Left >= work.Left && bounds.Top >= work.Top &&
                bounds.Right <= work.Right && bounds.Bottom <= work.Bottom;
            Evidence.Write("display-effective actual={0}x{1} fullscreen={2} window={3},{4},{5},{6} work={7},{8},{9},{10} contained={11}",
                Screen.width, Screen.height, Screen.fullScreen, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
                work.Left, work.Top, work.Right, work.Bottom, contained);
        }

        private static IntPtr OwnWindow()
        {
            IntPtr window = GetActiveWindow();
            if (IsUnityWindow(window))
                return window;
            window = GetForegroundWindow();
            return IsUnityWindow(window) ? window : IntPtr.Zero;
        }

        private static bool IsUnityWindow(IntPtr window)
        {
            if (window == IntPtr.Zero)
                return false;
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner != GetCurrentProcessId())
                return false;
            var name = new StringBuilder(64);
            return GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "UnityWndClass";
        }

        private static bool TryWorkArea(IntPtr window, out Rect work)
        {
            MonitorInfo info = new MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(MonitorInfo));
            IntPtr monitor = MonitorFromWindow(window, window == IntPtr.Zero ? 1u : 2u);
            bool found = monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info);
            work = info.Work;
            return found && work.Width > 0 && work.Height > 0;
        }
    }
}
