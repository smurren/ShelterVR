using System;
using System.Runtime.InteropServices;

namespace ShelterVR.G1B
{
    // Only the launcher requests foreground. The game can repair missing
    // keyboard focus on its own already-foreground Unity thread once.
    internal sealed class LaunchFocus
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetFocus();
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr window);
        [DllImport("kernel32.dll")] private static extern uint GetTickCount();

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int x, y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        private bool observed, havePointer, moved;
        private Point previous;
        private bool inside, seenClick;
        private int lastState=-1, reports;
        internal static LaunchFocus Startup;
        internal void Pad(int count,bool focused,bool ready,bool armed,bool quiet,bool owns)
        {
            if(!Timeline.Recording || reports>=24)return;
            int state=(count<<5)|(focused?1:0)|(ready?2:0)|(armed?4:0)|(quiet?8:0)|(owns?16:0);
            if(state==lastState)return;
            ++reports;lastState=state;
            Evidence.Write("pad tick={0} devices={1} unity={2} runtime={3} armed={4} neutral={5} owner={6}",
                GetTickCount(),count,focused,ready,armed,quiet,owns);
        }

        // Only in the interactive startup window. Log transitions, never coordinates.
        internal void Pointer()
        {
            if(!Timeline.Recording)return;
            if(!seenClick && UnityEngine.Input.GetMouseButtonDown(0)){seenClick=true;Record("first click",false);}
            Point point;
            if (!GetCursorPos(out point)) return;
            IntPtr window = GetActiveWindow();
            bool over = window != IntPtr.Zero && WindowFromPoint(point) == window;
            bool firstMove = havePointer && !moved && (point.x != previous.x || point.y != previous.y);
            if(havePointer && foregroundBefore!=(window!=IntPtr.Zero && window==GetForegroundWindow()))Record("foreground transition",false);
            foregroundBefore=window!=IntPtr.Zero && window==GetForegroundWindow();
            if (!havePointer || firstMove || inside != over)
                Evidence.Write("pointer tick={0} inside={1} firstChange={2}", GetTickCount(), over, firstMove);
            previous = point;
            moved |= firstMove;
            inside = over;
            havePointer = true;
        }

        private bool foregroundBefore;
        internal void Observe()
        {
            if (observed) return;
            observed = true;Startup=this;
            Record("first update", false);
        }

        internal void Record(string stage, bool repair)
        {
            IntPtr active = GetActiveWindow();
            IntPtr focus = GetFocus();
            bool foreground = active != IntPtr.Zero && active == GetForegroundWindow();
            if (repair && foreground && focus == IntPtr.Zero && active == GetForegroundWindow())
                SetFocus(active);
            Evidence.Write("focus stage={0} tick={1} active={2} foreground={3} keyboard={4} after={5}",
                stage, GetTickCount(), active, foreground, focus, GetFocus());
        }
    }
}
