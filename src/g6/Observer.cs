using System;
using System.Collections.Generic;
using Process = System.Diagnostics.Process;

namespace ShelterVR.Readiness
{
    public static class RuntimeObserver
    {
        static T? Read<T>(Func<T> getter, string field, List<string> issues) where T : struct
        {
            try { return getter(); }
            catch (Exception error)
            {
                issues.Add(field + ": " + error.GetBaseException().Message);
                return null;
            }
        }

        static Observation Observe(Process process, string name)
        {
            var issues = new List<string>();
            return new Observation {
                Name = name,
                Id = Read(() => process.Id, "ID", issues),
                Session = Read(() => process.SessionId, "session", issues),
                Start = Read(() => process.StartTime.ToUniversalTime().Ticks, "start time", issues),
                Live = Read(() => !process.HasExited, "exit status", issues),
                Issues = String.Join(", ", issues)
            };
        }

        public static string Check(string expected, out string report)
        {
            int session;
            using (Process current = Process.GetCurrentProcess()) session = current.SessionId;
            var rows = new List<Observation>();
            foreach (string name in ReadinessPolicy.Names)
            {
                Process[] processes;
                try { processes = Process.GetProcessesByName(name); }
                catch (Exception error)
                {
                    throw new InvalidOperationException("SteamVR process enumeration failed for " +
                        name + ": " + error.GetBaseException().Message, error);
                }
                try
                {
                    foreach (Process process in processes) rows.Add(Observe(process, name));
                }
                finally
                {
                    foreach (Process process in processes) process.Dispose();
                }
            }
            return ReadinessPolicy.Select(rows.ToArray(), session, expected, out report);
        }
    }
}
