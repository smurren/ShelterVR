using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace ShelterVR.G1B
{
    // Optional forest measurement. Only copy value types during stereo.
    // All comparison draws use a separate target after native retirement.
    internal sealed class ViewProbe
    {
        private struct View
        {
            internal Vector3 position;
            internal Quaternion rotation;
            internal Matrix4x4 projection;
        }
        private readonly View[] current = new View[2], selected = new View[2];
        private long last, previous, best;
        private int frame, lastFrame;
        private float heading;
        private bool announced;
        private struct Optics
        {
            internal int frame, index, width, height, filter;
            internal float yaw, x, y, offsetX, offsetY;
        }
        private readonly Optics[] samples = new Optics[9000];
        private int used;

        internal void Observe(int id, int index, Camera eye)
        {
            if (used == samples.Length) return;
            RenderTexture target = eye.targetTexture;
            Matrix4x4 matrix = eye.projectionMatrix;
            samples[used++] = new Optics { frame = id, index = index,
                width = target ? target.width : 0, height = target ? target.height : 0,
                filter = target ? (int)target.filterMode : -1, yaw = Timeline.Heading(eye.transform.forward),
                x = matrix.m00, y = matrix.m11, offsetX = matrix.m02, offsetY = matrix.m12 };
        }

        internal void Record(int index, Vector3 position, Quaternion rotation, Matrix4x4 projection)
        {
            current[index] = new View { position = position, rotation = rotation, projection = projection };
        }

        internal bool Select(int id, long cycles, float yaw)
        {
            if (lastFrame + 1 != id) previous = last = 0;
            lastFrame = id;
            // Prefer sustained cost over a single stall. Save the closing pose.
            long score = Math.Min(previous, Math.Min(last, cycles));
            previous = last;
            last = cycles;
            if (score <= best) return false;
            best = score;
            frame = id;
            heading = yaw;
            selected[0] = current[0];
            selected[1] = current[1];
            if (announced || best < 30000000) return false;
            announced = true;
            return true;
        }

        internal void Run(Camera eye, EyeTiming timing, Renderer tint, int width, int height, string dir, Assembly game)
        {
            using (var writer = new StreamWriter(Path.Combine(dir, "optics.csv")))
            {
                writer.WriteLine("frame,eye,width,height,filter,yaw,m00,m11,m02,m12");
                for (int i = 0; i < used; ++i)
                {
                    Optics s = samples[i];
                    writer.WriteLine(String.Format(CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3},{4},{5:R},{6:R},{7:R},{8:R},{9:R}", s.frame, s.index,
                        s.width, s.height, s.filter, s.yaw, s.x, s.y, s.offsetX, s.offsetY));
                }
            }
            if (frame == 0) { Evidence.Write("view comparison skipped, no consecutive cost samples"); return; }
            int mask = eye.cullingMask;
            float[] stock = eye.layerCullDistances;
            bool occlusion = eye.useOcclusionCulling;
            bool hide = tint && tint.enabled;
            RenderTexture saved = RenderTexture.active;
            var audit = new VisibilityAudit(game);
            var scratch = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            // Warm both views, then reverse the order to expose cache/order effects.
            string[] tests = { "warm", "stockRange", "default300", "default120", "rock120", "noFoliage", "baked" };
            string[] rows = new string[1 + 2 * (tests.Length * 2 - 1)];
            int count = 0;
            rows[count++] = "source,heading,score,pass,mode,eye,mask,occlusion,d0,d10,d11,d12,begin,end,cycles";
            try
            {
                if (!scratch.Create() || scratch.width != width || scratch.height != height)
                    throw new InvalidOperationException("View probe target unavailable");
                if (hide) tint.enabled = false;
                eye.targetTexture = scratch;
                eye.rect = new Rect(0, 0, 1, 1);
                eye.aspect = (float)width / height;
                for (int pass = 0; pass < 2; ++pass)
                for (int j = 0; j < tests.Length - pass; ++j)
                {
                    int test = pass == 0 ? j : tests.Length - 1 - j;
                    float[] distances = (float[])stock.Clone();
                    if (test == 2 || test == 3) distances[0] = test == 2 ? 300f : 120f;
                    if (test == 4) distances[10] = 120f;
                    eye.layerCullDistances = distances;
                    eye.cullingMask = test == 5 ? mask & ~((1 << 11) | (1 << 12)) : mask;
                    eye.useOcclusionCulling = test == 6;
                    timing.flags = 0;
                    for (int i = 0; i < 2; ++i)
                    {
                        timing.index = i;
                        eye.transform.position = selected[i].position;
                        eye.transform.rotation = selected[i].rotation;
                        eye.ResetWorldToCameraMatrix();
                        eye.projectionMatrix = selected[i].projection;
                        long begin = Timeline.Now(), start = Timeline.Cycles();
                        eye.Render();
                        long end = Timeline.Now(), used = Timeline.Cycles() - start;
                        float[] actual = eye.layerCullDistances;
                        rows[count++] = String.Format(CultureInfo.InvariantCulture,
                            "{0},{1:R},{2},{3},{4},{5},{6},{7},{8:R},{9:R},{10:R},{11:R},{12},{13},{14}",
                            frame, heading, best, pass, tests[test], i, eye.cullingMask, eye.useOcclusionCulling,
                            actual[0], actual[10], actual[11], actual[12], begin, end, used);
                    }
                    if (timing.flags != (test == 6 ? 12 : 48))
                        throw new InvalidOperationException("View probe pre-cull mismatch");
                }
            }
            finally
            {
                if (hide && tint) tint.enabled = true;
                eye.targetTexture = null;
                RenderTexture.active = saved;
                scratch.Release();
                UnityEngine.Object.Destroy(scratch);
                eye.layerCullDistances = stock;
                eye.cullingMask = mask;
                eye.useOcclusionCulling = occlusion;
            }
            File.WriteAllLines(Path.Combine(dir, "views.csv"), rows);
            Evidence.Write("view comparison source={0} heading={1:R} dense={2} draws={3}", frame, heading, announced, count - 1);
            audit.Observe("after-view-comparison", false);
        }
    }
}
