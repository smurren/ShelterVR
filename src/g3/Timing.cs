using System;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ShelterVR.G1B
{
    // Callback boundaries within Camera.Render. Missing callbacks remain zero.
    public sealed class EyeTiming : MonoBehaviour
    {
        internal int index;
        internal Camera probe;
        internal ViewProbe views;
        internal int flags;
        internal float[] verifyDistances;
        internal readonly int[] verifiedPhase = new int[] { -1, -1 };
        internal int phase;
        private void OnPreCull()
        {
            if (!System.Object.ReferenceEquals(probe, null))
                flags |= (probe.useOcclusionCulling ? 4 : 16) << index;
            if (verifyDistances != null)
            {
                float[] actual = probe.layerCullDistances;
                for (int i = 0; i < actual.Length; i++)
                    if (actual[i] != verifyDistances[i]) throw new InvalidOperationException("Eye range differs");
                verifiedPhase[index] = phase;
                Evidence.Write("range phase={0} eye={1} d0={2} d10={3} d11={4} d12={5}",
                    phase, index, actual[0], actual[10], actual[11], actual[12]);
            }
            Timeline.Eye(index, false);
        }
        private void OnPreRender()
        {
            Timeline.Eye(index, true);
            if (views != null && (Time.frameCount & 15) == 0) views.Observe(Time.frameCount, index, probe);
        }
    }

    // Stock camera callbacks bracket the desktop draw on the Unity CPU timeline.
    public sealed class DesktopTiming : MonoBehaviour
    {
        internal long begin, end;
        internal int frame;
        internal RenderTexture source;
        internal Observer interfaceOwner;
        internal Rect crop;
        internal bool mirrored, failed;
        private int mask;
        private bool masked;
        private Material opaque;
        private Material MirrorMaterial()
        {
            if (!opaque)
            {
                opaque = new Material(@"Shader ""ShelterVR/OpaqueMirror"" {
                    Properties { _MainTex (""Eye"", 2D) = ""white"" {} }
                    SubShader { Pass { ZTest Always ZWrite Off Cull Off Blend Off ColorMask RGB
                        Fog { Mode Off }
                        SetTexture [_MainTex] { combine texture }
                    } }
                }");
                if (!opaque.shader || !opaque.shader.isSupported)
                    throw new InvalidOperationException("Unsupported mirror material");
            }
            return opaque;
        }
        private void OnDestroy() { if (opaque) Destroy(opaque); }

        internal void Restore() { Restore(false); }

        private void Restore(bool post)
        {
            if (!masked) return;
            if (camera) camera.cullingMask = mask;
            masked = false;
            if (!post)
            {
                failed = true;
                Evidence.Write("mirror disabled, missed desktop post-render");
            }
        }

        private void OnPreCull()
        {
            Restore();
            frame = Time.frameCount;
            begin = Timeline.Now();
            Timeline.Desktop();
            end = 0;
            mirrored = false;
            if (!failed && source && source.IsCreated() && Time.timeScale > 0f && !camera.targetTexture && (interfaceOwner==null || !interfaceOwner.UsesPanel()))
            {
                mask = camera.cullingMask;
                masked = true;
                camera.cullingMask = 0;
            }
        }

        private void OnPostRender()
        {
            if (masked)
            {
                Restore(true);
                GL.PushMatrix();
                try
                {
                    GL.LoadPixelMatrix(0, 1, 1, 0);
                    Rect rect=new Rect(0,0,1,1);
                    if(MotionProof.MirrorSample!=0)
                    {
                        VisibilityProof.Pixels("clear",null);
                        Graphics.DrawTexture(rect, source, crop, 0, 0, 0, 0);
                        VisibilityProof.Pixels("legacy",null);
                    }
                    // Eye alpha is material output, not desktop coverage.
                    Graphics.DrawTexture(rect, source, crop, 0, 0, 0, 0, MirrorMaterial());
                    if(MotionProof.MirrorSample!=0) VisibilityProof.Pixels("opaque",null);
                    mirrored = true;
                }
                catch (Exception error)
                {
                    failed = true;
                    Evidence.Write("mirror disabled {0}", error.Message);
                }
                finally { GL.PopMatrix(); }
            }
            end = Timeline.Now();
            Timeline.DesktopEnd();
        }
        private void OnDisable() { Restore(); }
    }

    // Signed markers bracket selected stock callbacks. Keep only long gaps,
    // plus the marker counts that establish actual coverage. No frame I/O.
    public static class LoopTrace
    {
        // WindAffected.Update asks for the same tagged camera hundreds of
        // times per frame. Share only that lookup, never a transform or joint.
        private static Camera windOwner, windCamera;
        private static int windFrame=-1, lookups, hits, mismatches;
        internal static void WindOwner(Camera value)
        {
            windOwner=value;
            windCamera=null;
            windFrame=-1;
        }
        public static Camera WindCamera()
        {
            if (System.Object.ReferenceEquals(windOwner,null)) return Camera.main;
            int frame=Time.frameCount;
            if (windFrame==frame && windCamera && windCamera.enabled)
            {
                ++hits;
                if (MotionProof.CheckWind && windCamera!=Camera.main)
                    ++mismatches;
                return windCamera;
            }
            ++lookups;
            Camera found=Camera.main;
            windCamera=found==windOwner ? found : null;
            windFrame=frame;
            return found;
        }
        private struct Gap
        {
            internal long start, end;
            internal int before, after, frame;
        }
        private static readonly Gap[] gaps = new Gap[1024];
        private static readonly int[] calls = new int[32];
        private static int count, prior, active;
        internal static int Active { get { return active; } }
        private static long previous;

        public static void Mark(int id)
        {
            if (previous == 0) return;
            long now = Timeline.Now();
            if (now - previous >= 50000 && count < gaps.Length)
                gaps[count++] = new Gap { start = previous, end = now, before = prior,
                    after = id, frame = Time.frameCount };
            if(AudioTrace.Enabled && id!=0 && Math.Abs(id)<=22)
            {
                if(id>0)active|=1<<id;
                else active&=~(1<<-id);
            }
            prior = id;
            previous = now;
            if (id > 0) calls[id]++;
        }

        internal static void BeginFrame(long done)
        {
            prior = 0;
            active = 0;
            previous = done;
        }

        internal static void Save(string dir)
        {
            previous = 0;
            Evidence.Write("wind camera lookups={0} reused={1} mismatches={2}",lookups,hits,mismatches);
            using (StreamWriter file = new StreamWriter(Path.Combine(dir, "loop.csv")))
            {
                file.WriteLine("frame,from,to,begin,end");
                for (int i = 0; i < count; i++)
                {
                    Gap g = gaps[i];
                    file.WriteLine("{0},{1},{2},{3},{4}", g.frame, g.before, g.after, g.start, g.end);
                }
            }
            for (int i = 1; i < calls.Length; i++)
                if (calls[i] != 0) Evidence.Write("loop marker={0} count={1}", i, calls[i]);
            Evidence.Write("loop gaps={0} capacity={1}", count, gaps.Length);
        }
    }

    internal static class Timeline
    {
#if PLAYER
        internal static readonly bool Recording = false;
#else
        internal static readonly bool Recording = true;
#endif
        private static bool unsupported;
        internal static int Collections()
        {
            if (!Recording) return -1;
            if (unsupported) return -1;
            try { return GC.CollectionCount(0); }
            catch (NotImplementedException) { unsupported = true; return -1; }
        }
        [DllImport("kernel32.dll")]
        private static extern bool QueryPerformanceCounter(out long value);

        internal static long Now()
        {
            long value;
            QueryPerformanceCounter(out value);
            return value;
        }

        [DllImport("kernel32.dll")]
        private static extern bool QueryThreadCycleTime(IntPtr thread, out long value);
        internal static long Cycles()
        {
            if (!Recording) return 0;
            long value;
            return QueryThreadCycleTime(new IntPtr(-2), out value) ? value : 0;
        }

        // Absolute scheduled cycles, including any spinning, on the inline Unity thread.
        // Reset at the end of each observed frame. No heap snapshots or live reporting.
        private struct Cost
        {
            internal long firstFixed, late, leftCull, leftRender, rightCull, rightRender;
            internal long cFixed, cUpdate, cLate, cDesktop, cDesktopEnd, cEof, cPose, cLeftCull, cLeftRender,
                cLeft, cRightCull, cRightRender, cRight, cDone;
        }
        private static Cost cost;
        internal static long EyeCycles { get { return cost.cRight - cost.cPose; } }
        private static readonly Cost[] costs = new Cost[Recording ? 72000 : 0];
        internal static void Update() { LoopTrace.Mark(29); cost.cUpdate = Cycles(); }
        internal static void Late()
        {
            if (!Recording) return;
            LoopTrace.Mark(30);
            LoopTrace.BeginFrame(0);
            cost.late = Now();
            cost.cLate = Cycles();
            AudioTrace.BeginLate();
        }
        internal static void Desktop() { AudioTrace.EndLate(); cost.cDesktop = Cycles(); }
        internal static void DesktopEnd() { cost.cDesktopEnd = Cycles(); }
        internal static void Eof() { cost.cEof = Cycles(); }
        internal static void Pose() { cost.cPose = Cycles(); }
        internal static void Eye(int index, bool render)
        {
            if (!Recording) return;
            if (index == 0)
            {
                if (render) { cost.leftRender = Now(); cost.cLeftRender = Cycles(); }
                else { cost.leftCull = Now(); cost.cLeftCull = Cycles(); }
            }
            else
            {
                if (render) { cost.rightRender = Now(); cost.cRightRender = Cycles(); }
                else { cost.rightCull = Now(); cost.cRightCull = Cycles(); }
            }
        }
        internal static void Drawn(int index)
        {
            if (index == 0) cost.cLeft = Cycles();
            else cost.cRight = Cycles();
        }

        internal struct Sample
        {
            internal long update, desktopStart, desktopEnd, eof, pose, left, right, done;
            internal int frame, fixedCount, status, generation;
            internal float game, delta, smooth, fixedTime, mouse, stick, yaw, pitch, lYaw, rYaw;
            internal Vector3 camera, player, visualPlayer;
            internal Vector2 orbit;
            internal float playerYaw;
            internal Vector3 origin;
            internal float heading, fraction;
            internal int modes, collections, profile, percent, occlusion;
            internal long blitStart, blitEnd;
            internal int uiFlags;
            internal long uiStock,uiComposite,padCycles;
        }
        private struct Step
        {
            internal long qpc;
            internal int id, frame;
            internal float time, mouse, stick, yaw, smooth;
            internal Vector3 camera, player;
        }
        private static readonly Sample[] samples = new Sample[Recording ? 72000 : 0];
        private static readonly Step[] steps = new Step[Recording ? 36000 : 0];
        private static int count, stepCount, lost, lostSteps;

        internal static void Fixed(int id, Vector3 camera, Vector3 player, float yaw)
        {
            if (!Recording) return;
            LoopTrace.Mark(28);
            if (cost.firstFixed == 0) { cost.firstFixed = Now(); cost.cFixed = Cycles(); }
            if (stepCount >= steps.Length) { lostSteps++; return; }
            steps[stepCount++] = new Step { id = id, qpc = Now(), frame = Time.frameCount,
                time = Time.fixedTime, mouse = Input.GetAxis("Mouse X"), stick = MotionProof.Turn != 0 ? MotionProof.Turn : Input.GetAxisRaw("X Axis 2"),
                yaw = yaw, camera = camera, player = player, smooth = Time.smoothDeltaTime };
        }

        internal static float Heading(Vector3 direction)
        {
            return Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        }

        internal static void Add(Sample item)
        {
            if (!Recording) return;
            AudioTrace.EndLate();
            cost.cDone = Cycles();
            if (count < samples.Length) { costs[count] = cost; samples[count++] = item; }
            else lost++;
            cost = new Cost();
            LoopTrace.BeginFrame(item.done);
        }

        internal static void Save(string dir)
        {
            if (!Recording) return;
            LoopTrace.Save(dir);
            Evidence.Write("timing frames={0} fixed={1} lost={2} lostFixed={3}", count, stepCount, lost, lostSteps);
            using (StreamWriter writer = new StreamWriter(Path.Combine(dir, "unity.csv")))
            {
                writer.WriteLine("frame,fixedCount,status,generation,update,desktopStart,desktopEnd,eof,pose,left,right,done,game,delta,smooth,fixedTime,mouse,stick,yaw,pitch,leftYaw,rightYaw,cx,cy,cz,px,py,pz,playerYaw,orbitX,orbitY,modes,collections,anchorX,anchorY,anchorZ,heading,fraction,profile,percent,blitStart,blitEnd,occlusion,visualX,visualY,visualZ,uiFlags,uiStockCycles,uiCompositeCycles,padCycles");
                for (int i = 0; i < count; ++i)
                {
                    Sample r = samples[i];
                    writer.WriteLine(String.Format(CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12:R},{13:R},{14:R},{15:R},{16:R},{17:R},{18:R},{19:R},{20:R},{21:R},{22:R},{23:R},{24:R},{25:R},{26:R},{27:R},{28:R},{29:R},{30:R},{31},{32},{33:R},{34:R},{35:R},{36:R},{37:R},{38},{39},{40},{41},{42},{43:R},{44:R},{45:R},{46},{47},{48},{49}",
                        r.frame, r.fixedCount, r.status, r.generation, r.update, r.desktopStart, r.desktopEnd, r.eof,
                        r.pose, r.left, r.right, r.done, r.game, r.delta, r.smooth, r.fixedTime, r.mouse, r.stick,
                        r.yaw, r.pitch, r.lYaw, r.rYaw, r.camera.x, r.camera.y, r.camera.z, r.player.x, r.player.y, r.player.z,
                        r.playerYaw, r.orbit.x, r.orbit.y, r.modes, r.collections, r.origin.x, r.origin.y, r.origin.z, r.heading, r.fraction,r.profile,r.percent,r.blitStart,r.blitEnd,r.occlusion,r.visualPlayer.x,r.visualPlayer.y,r.visualPlayer.z,
                        r.uiFlags,r.uiStock,r.uiComposite,r.padCycles));
                }
            }
            using (StreamWriter writer = new StreamWriter(Path.Combine(dir, "cost.csv")))
            {
                writer.WriteLine("frame,firstFixed,late,leftCull,leftRender,rightCull,rightRender,cFixed,cUpdate,cLate,cDesktop,cDesktopEnd,cEof,cPose,cLeftCull,cLeftRender,cLeft,cRightCull,cRightRender,cRight,cDone");
                for (int i = 0; i < count; ++i)
                {
                    Cost c = costs[i];
                    writer.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17},{18},{19},{20}",
                        samples[i].frame,c.firstFixed,c.late,c.leftCull,c.leftRender,c.rightCull,c.rightRender,
                        c.cFixed,c.cUpdate,c.cLate,c.cDesktop,c.cDesktopEnd,c.cEof,c.cPose,c.cLeftCull,c.cLeftRender,c.cLeft,
                        c.cRightCull,c.cRightRender,c.cRight,c.cDone);
                }
            }
            using (StreamWriter writer = new StreamWriter(Path.Combine(dir, "fixed.csv")))
            {
                writer.WriteLine("id,qpc,frame,fixedTime,mouse,stick,cameraYaw,smooth,cx,cy,cz,px,py,pz");
                for (int i = 0; i < stepCount; ++i)
                {
                    Step r = steps[i];
                    writer.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R},{10:R},{11:R},{12:R},{13:R}",
                        r.id, r.qpc, r.frame, r.time, r.mouse, r.stick, r.yaw, r.smooth,
                        r.camera.x, r.camera.y, r.camera.z, r.player.x, r.player.y, r.player.z));
                }
            }
        }
    }
}
