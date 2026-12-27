using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    // These three stock visibility callbacks only assign their _update boolean.
    internal sealed class VisibilityAudit
    {
        private sealed class Entry
        {
            internal UnityObject Owner;
            internal FieldInfo Flag;
            internal int Id;
            internal bool Before;
        }

        private readonly List<Entry> entries = new List<Entry>();

        internal VisibilityAudit(Assembly game)
        {
            foreach (string name in new[] { "Billboard", "Fire", "WaterGeneration" })
            {
                Type type = game.GetType(name, true);
                FieldInfo flag = type.GetField("_update", BindingFlags.Instance | BindingFlags.NonPublic);
                if (flag == null || flag.FieldType != typeof(bool))
                    throw new InvalidOperationException("Unexpected visibility field " + name);
                UnityObject[] objects = UnityObject.FindObjectsOfType(type);
                foreach (UnityObject owner in objects)
                {
                    if (owner)
                        entries.Add(new Entry { Owner = owner, Flag = flag, Id = owner.GetInstanceID(),
                            Before = (bool)flag.GetValue(owner) });
                }
                Evidence.Write("visibility-sampled type={0} count={1}", name, objects.Length);
            }
        }

#if G3
        // These are live gameplay views. The stock callbacks own _update, and
        // Unity may not send another visible edge while an object stays in view.
        internal void Observe(string stage, bool duringDraw)
        {
            int changed = 0, missing = 0, different = 0, unavailable = 0;
            foreach (Entry entry in entries)
            {
                if (!entry.Owner)
                {
                    if (++missing <= 6)
                        Evidence.Write("visibility-missing stage={0} id={1} type={2}", stage, entry.Id,
                            entry.Flag.DeclaringType.Name);
                    continue;
                }
                bool current = (bool)entry.Flag.GetValue(entry.Owner);
                if (current == entry.Before) continue;
                // Renderer visibility is an independent observation. A sample
                // between camera calls need not describe the whole frame.
                Renderer renderer = ((Component)entry.Owner).renderer;
                bool visible = renderer && renderer.isVisible;
                if (!renderer) unavailable++;
                else if (visible != current) different++;
                if (++changed <= 8)
                    Evidence.Write("visibility-change stage={0} id={1} type={2} before={3} after={4} visible={5} name={6}",
                        stage, entry.Id, entry.Flag.DeclaringType.Name, entry.Before, current,
                        renderer ? visible.ToString() : "unknown", entry.Owner.name);
                entry.Before = current;
            }
            Evidence.Write("visibility stage={0} sampled={1} changed={2} missing={3} rendererDiff={4} unavailable={5}",
                stage, entries.Count, changed, missing, different, unavailable);
            if (duringDraw && missing != 0)
                throw new InvalidOperationException("Visibility owner disappeared during " + stage + " draw");
        }
#else
        internal int Compare(string stage)
        {
            int changed = 0;
            int missing = 0;
            foreach (Entry entry in entries)
            {
                if (!entry.Owner)
                {
                    missing++;
                    continue;
                }
                if ((bool)entry.Flag.GetValue(entry.Owner) != entry.Before)
                {
                    if (changed < 6)
                        Evidence.Write("visibility-change stage={0} id={1} type={2} before={3}",
                            stage, entry.Id, entry.Flag.DeclaringType.Name, entry.Before);
                    changed++;
                }
            }
            Evidence.Write("visibility stage={0} sampled={1} changed={2} missing={3}", stage, entries.Count,
                changed, missing);
            return changed + missing;
        }

        internal void Restore()
        {
            int restored = 0;
            int failed = 0;
            foreach (Entry entry in entries)
            {
                if (!entry.Owner)
                    continue;
                try
                {
                    if ((bool)entry.Flag.GetValue(entry.Owner) != entry.Before)
                    {
                        entry.Flag.SetValue(entry.Owner, entry.Before);
                        restored++;
                    }
                }
                catch (Exception error)
                {
                    if (failed++ == 0)
                        Evidence.Write("visibility-restore-error {0}", error.Message);
                }
            }
            Evidence.Write("visibility-restore restored={0} failed={1}", restored, failed);
            if (failed != 0)
                throw new InvalidOperationException("Visibility restoration incomplete.");
        }
#endif
    }
}
