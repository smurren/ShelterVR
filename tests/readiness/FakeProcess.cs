using System;
using System.Collections.Generic;

namespace Fixture
{
    // Linked only into the synthetic harness. No Windows process APIs.
    public sealed class FakeProcess : IDisposable
    {
        public static string Fault;
        public static int Created, Disposed;
        public static readonly List<string> Queries = new List<string>();
        readonly int id;
        bool disposed;

        FakeProcess(int value) { id = value; Created++; }

        public static void Reset(string fault)
        {
            Fault = fault;
            Created = Disposed = 0;
            Queries.Clear();
        }

        public static FakeProcess GetCurrentProcess() { return new FakeProcess(1); }

        public static FakeProcess[] GetProcessesByName(string name)
        {
            Queries.Add(name);
            if (name == "vrmonitor" && Fault == "enumerate") throw new Exception("denied");
            if (name == "ShelterVRG2B") return new FakeProcess[0];
            return new[] { new FakeProcess(10 * Queries.Count) };
        }

        void Check(string field)
        {
            if (disposed) throw new ObjectDisposedException("fake");
            if ((id == 1 && Fault == "current" && field == "session") ||
                (id == 20 && (Fault == field || Fault == "all")))
                throw new InvalidOperationException("outer", new Exception("denied"));
        }

        public int Id { get { Check("id"); return id; } }
        public int SessionId { get { Check("session"); return 2; } }
        public DateTime StartTime
        {
            get
            {
                Check("start");
                long ticks = 639000000000000000L + id + (Fault == "restart" && id == 30 ? 1 : 0);
                return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
            }
        }
        public bool HasExited { get { Check("exit"); return id == 20 && Fault == "exited"; } }
        public void Dispose()
        {
            if (disposed) throw new InvalidOperationException("Double disposal");
            disposed = true;
            Disposed++;
        }
    }
}
