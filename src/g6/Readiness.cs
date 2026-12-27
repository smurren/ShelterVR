using System;
using System.Collections.Generic;
using System.Globalization;

namespace ShelterVR.Readiness
{
    public sealed class Observation
    {
        public string Name, Issues;
        public int? Id, Session;
        public long? Start;
        public bool? Live;
    }

    public static class ReadinessPolicy
    {
        const string Probe = "ShelterVRG2B";
        internal static IEnumerable<string> Names
        {
            get { return new[] { "vrserver", "vrcompositor", "vrmonitor", Probe }; }
        }

        public static string Select(Observation[] rows, int session, string expected, out string report)
        {
            var culture = CultureInfo.InvariantCulture;
            string current = session.ToString(culture);
            if (session <= 0)
                throw new InvalidOperationException("An interactive Windows session is required (session=" + current + ").");

            var keys = new List<string>();
            var problems = new List<string>();
            var summary = new List<string>();
            foreach (string name in Names)
            {
                var details = new List<string>();
                int verified = 0, unknown = 0;
                Observation candidate = null;
                foreach (Observation row in rows)
                {
                    if (!String.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    string state;
                    // A known exit takes precedence over missing fields. Probes compete across sessions.
                    if (row.Live == false) state = "exited";
                    else if (name != Probe && row.Session.HasValue && row.Session != session)
                        state = "other-session";
                    else if (!row.Session.HasValue || row.Live != true ||
                             !(row.Id > 0) || !(row.Start > 0))
                    {
                        state = "unverified metadata";
                        unknown++;
                    }
                    else
                    {
                        state = "live";
                        verified++;
                        candidate = row;
                    }
                    details.Add(String.Format(culture, "pid={0} session={1} startUtcTicks={2} status={3} {4}",
                        row.Id, row.Session, row.Start, state, row.Issues).TrimEnd());
                }

                summary.Add(String.Format(culture, "{0} raw={1} verified={2} unverified={3} [{4}]",
                    name, details.Count, verified, unknown, String.Join(" | ", details)));
                if (unknown != 0) problems.Add(name + " has inaccessible or invalid process metadata");
                if (name == Probe)
                {
                    if (verified != 0) problems.Add("Another G2B probe is running");
                }
                else if (verified == 0)
                    problems.Add(name + (details.Count == 0 ? " missing" : " has no verified live process in session " + current));
                else if (verified > 1)
                    problems.Add(name + " has duplicate live processes in session " + current);
                else
                    keys.Add(String.Format(culture, "{0}={1}/{2}", name, candidate.Id, candidate.Start));
            }

            string identity = current + " " + String.Join(" ", keys);
            if (problems.Count == 0 && !String.IsNullOrEmpty(expected) && expected != identity)
                problems.Add("SteamVR identity changed: expected [" + expected + "], observed [" + identity + "]");
            report = "SteamVR session=" + current + ". " + String.Join(". ", summary);
            if (problems.Count != 0)
                throw new InvalidOperationException(report + ". " + String.Join(". ", problems) + ". Launch cancelled.");
            return identity;
        }
    }
}
