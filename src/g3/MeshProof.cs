using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Desktop-only render comparison. Temporary proxies are retired explicitly.
    // Original-renderer batch storage belongs to the disposable scene.
    internal sealed class MeshProof
    {
        private sealed class Entry
        {
            internal Renderer source;
            internal MeshRenderer proxy;
            internal MeshFilter filter;
            internal bool skin, batchable, wind;
        }

        internal struct View
        {
            internal int frame, eye;
            internal Vector3 position;
            internal Quaternion rotation;
            internal Matrix4x4 projection;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly Dictionary<Mesh, bool> readable = new Dictionary<Mesh, bool>();
        private readonly Dictionary<string, int> rejected = new Dictionary<string, int>();
        private readonly Dictionary<Mesh, bool> stockMeshes = new Dictionary<Mesh, bool>();
        private readonly Dictionary<Mesh, bool> combinedMeshes = new Dictionary<Mesh, bool>();
        private readonly List<Mesh> bakedMeshes = new List<Mesh>();
        private int vertices, skins, regular;
        private StreamWriter inventory;
        [DllImport("sv.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
        internal static extern int OfflineQueryBegin();
        [DllImport("sv.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
        internal static extern int OfflineQueryEnd();
        [DllImport("sv.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
        internal static extern int OfflineQueryRead(out long span,out long vertices);
        private static bool BindPose(SkinnedMeshRenderer skin, Mesh mesh)
        {
            if (!ForestBatch.Near(skin.localToWorldMatrix, skin.transform.localToWorldMatrix)) return false;
            Matrix4x4[] bind = mesh.bindposes;
            Transform[] bones = skin.bones;
            if (bind == null || bones == null || bind.Length == 0 || bind.Length != bones.Length) return false;
            Matrix4x4 inverse = skin.worldToLocalMatrix;
            for (int i = 0; i < bones.Length; ++i)
                if (!bones[i] || !ForestBatch.Near(inverse * bones[i].localToWorldMatrix * bind[i], Matrix4x4.identity))
                    return false;
            return true;
        }

        // A frozen, single-bone deformation has an unambiguous exact CPU
        // equivalent. Test it without advancing the stock simulation. Never
        // replace live animation or approximate blended vertices here.
        private Mesh FreezeSkin(SkinnedMeshRenderer skin, Mesh mesh)
        {
            if (!ForestBatch.Near(skin.localToWorldMatrix, skin.transform.localToWorldMatrix))
            { Reject("deform-transform"); return null; }
            Matrix4x4[] bind = mesh.bindposes;
            Transform[] bones = skin.bones;
            BoneWeight[] weights = mesh.boneWeights;
            if (bind == null || bones == null || bind.Length == 0 || bind.Length != bones.Length ||
                weights == null || weights.Length != mesh.vertexCount)
            { Reject("deform-layout"); return null; }
            Matrix4x4 inverse = skin.worldToLocalMatrix;
            var matrices = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; ++i)
            {
                if (!bones[i]) { Reject("deform-bone"); return null; }
                Matrix4x4 matrix = inverse * bones[i].localToWorldMatrix * bind[i];
                for (int j = 0; j < 16; ++j)
                    if (Single.IsNaN(matrix[j]) || Single.IsInfinity(matrix[j]))
                    { Reject("deform-matrix"); return null; }
                Vector3 x = matrix.MultiplyVector(Vector3.right), y = matrix.MultiplyVector(Vector3.up),
                    z = matrix.MultiplyVector(Vector3.forward);
                if (Mathf.Abs(x.sqrMagnitude-1) > .0001f || Mathf.Abs(y.sqrMagnitude-1) > .0001f ||
                    Mathf.Abs(z.sqrMagnitude-1) > .0001f || Mathf.Abs(Vector3.Dot(x,y)) > .0001f ||
                    Mathf.Abs(Vector3.Dot(x,z)) > .0001f || Mathf.Abs(Vector3.Dot(y,z)) > .0001f ||
                    Vector3.Dot(Vector3.Cross(x,y),z) < .9999f) { Reject("deform-matrix"); return null; }
                matrices[i] = matrix;
            }
            Vector3[] positions = mesh.vertices, normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            for (int i = 0; i < weights.Length; ++i)
            {
                BoneWeight weight = weights[i];
                if (weight.weight0 != 1 || weight.weight1 != 0 || weight.weight2 != 0 || weight.weight3 != 0 ||
                    weight.boneIndex0 < 0 || weight.boneIndex0 >= matrices.Length)
                { Reject("deform-weight"); return null; }
                Matrix4x4 matrix = matrices[weight.boneIndex0];
                positions[i] = matrix.MultiplyPoint3x4(positions[i]);
                if (normals.Length == positions.Length)
                    normals[i] = matrix.MultiplyVector(normals[i]);
                if (tangents.Length == positions.Length)
                {
                    Vector4 previous = tangents[i];
                    Vector3 direction = matrix.MultiplyVector(new Vector3(previous.x,previous.y,previous.z));
                    tangents[i] = new Vector4(direction.x,direction.y,direction.z,previous.w);
                }
            }
            Mesh baked = (Mesh)UnityObject.Instantiate(mesh);
            bakedMeshes.Add(baked);
            baked.vertices = positions;
            if (normals.Length == positions.Length) baked.normals = normals;
            if (tangents.Length == positions.Length) baked.tangents = tangents;
            baked.bounds = skin.localBounds;
            return baked;
        }



        private void Reject(string reason)
        {
            int count;
            rejected.TryGetValue(reason, out count);
            rejected[reason] = count + 1;
        }

        private void Prepare(Renderer source, bool deform)
        {
            if (!source || !source.enabled || source.gameObject.layer != 0 || source.isPartOfStaticBatch ||
                source.useLightProbes) return;
            SkinnedMeshRenderer skin = source as SkinnedMeshRenderer;
            if (!skin && !(source is MeshRenderer)) return;
            if (!ForestBatch.ForestGeometry(source.transform, skin)) { Reject("hierarchy"); return; }
            bool wind;
            if (!ForestBatch.Materials(source, out wind)) { Reject("material"); return; }
            MeshFilter filter = source.GetComponent(typeof(MeshFilter)) as MeshFilter;
            Mesh mesh = skin ? skin.sharedMesh : (filter ? filter.sharedMesh : null);
            if (!mesh || mesh.vertexCount == 0 || source.sharedMaterials.Length != mesh.subMeshCount)
            { Reject("mesh"); return; }
            if (entries.Count >= 1200 || vertices + mesh.vertexCount > 400000)
            { Reject("budget"); return; }
            Mesh replacement = mesh;
            if (skin && deform)
            {
                try { replacement = FreezeSkin(skin, mesh); }
                catch (Exception) { Reject("deform-unavailable"); replacement = null; }
                if (!replacement) return;
            }
            else if (skin)
            {
                bool matches;
                try { matches = BindPose(skin, mesh); }
                catch (Exception) { matches = false; }
                if (!matches) { Reject("pose"); return; }
            }
            bool batchable = ForestBatch.Readable(mesh, readable);
            if (!skin && !batchable) { Reject("readable"); return; }
            GameObject owner = new GameObject("ShelterVR mesh proof");
            try
            {
                owner.layer = source.gameObject.layer;
                owner.transform.parent = source.transform;
                owner.transform.localPosition = Vector3.zero;
                owner.transform.localRotation = Quaternion.identity;
                owner.transform.localScale = Vector3.one;
                if (!ForestBatch.Near(owner.transform.localToWorldMatrix, source.localToWorldMatrix))
                {
                    Reject("transform");
                    UnityObject.Destroy(owner);
                    return;
                }
                MeshFilter target = (MeshFilter)owner.AddComponent(typeof(MeshFilter));
                MeshRenderer proxy = (MeshRenderer)owner.AddComponent(typeof(MeshRenderer));
                proxy.enabled = false;
                target.sharedMesh = replacement;
                proxy.sharedMaterials = source.sharedMaterials;
                proxy.castShadows = source.castShadows;
                proxy.receiveShadows = source.receiveShadows;
                proxy.lightmapIndex = source.lightmapIndex;
                proxy.lightmapTilingOffset = source.lightmapTilingOffset;
                proxy.useLightProbes = false;
                entries.Add(new Entry { source = source, proxy = proxy, filter = target,
                    skin = skin, batchable = batchable, wind = wind });
                stockMeshes[mesh] = true;
                stockMeshes[replacement] = true;
                vertices += mesh.vertexCount;
                if (skin) skins++; else regular++;
                inventory.WriteLine("eligible,{0},{1},{2},{3},{4},{5}", source.GetInstanceID(),
                    skin != null, mesh.vertexCount, mesh.subMeshCount, batchable, wind);
            }
            catch
            {
                UnityObject.Destroy(owner);
                throw;
            }
        }

        private void Select(bool skin, bool regular)
        {
            foreach (Entry e in entries)
            {
                bool use = e.skin ? skin : regular;
                e.source.enabled = !use;
                e.proxy.enabled = use;
            }
        }
        private bool Combine(bool wind)
        {
            if (!ForestBatch.BatchLicense()) { inventory.WriteLine("batch-license-unavailable"); return false; }
            var objects = new List<GameObject>();
            foreach (Entry e in entries)
                if (e.batchable && e.wind == wind && !e.proxy.isPartOfStaticBatch) objects.Add(e.proxy.gameObject);
            if (objects.Count < 2) { inventory.WriteLine("batch-insufficient"); return false; }
            long begin = Timeline.Now();
            StaticBatchingUtility.Combine(objects.ToArray(), null);
            int count = 0;
            foreach (Entry e in entries)
            {
                Mesh mesh = e.filter.sharedMesh;
                if (mesh && !stockMeshes.ContainsKey(mesh)) combinedMeshes[mesh] = true;
                if (e.wind == wind && e.proxy.isPartOfStaticBatch) count++;
            }
            inventory.WriteLine("batch,{0},{1},{2},{3},{4}", wind, objects.Count, count, combinedMeshes.Count, Timeline.Now() - begin);
            return count > 0;
        }



        private bool BatchOriginals(Renderer[] renderers, int layer, string groupSelection, string shader)
        {
            ForestBatch.Result result = ForestBatch.Batch(renderers, layer, groupSelection, shader);
            inventory.WriteLine("direct,{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}", groupSelection, shader,
                result.eligible, result.affected, result.vertices, result.meshes, result.prepare, result.combine,
                result.changed, result.boundsChanged);
            inventory.WriteLine(String.Format(CultureInfo.InvariantCulture, "bounds,{0},{1},{2},{3:R},{4:R}",
                groupSelection, shader, result.boundsOutside, result.maxOutside, result.maxCenterShift));
            if (groupSelection == "walls" && result.changed != 0)
                throw new InvalidOperationException("Wall batch changed original renderer state");
            return result.affected > 0;
        }

        private static void NativeSamples(Camera camera, View[] views, RenderTexture full,
            Texture2D tile, StreamWriter file, Color32[][] control, string mode)
        {
            const int side = 192;
            for (int eye = 0; eye < views.Length; ++eye)
            {
                Draw(camera, views[eye], full);
                RenderTexture.active = full;
                for (int y = 0; y < 3; ++y)
                for (int x = 0; x < 4; ++x)
                {
                    int index = eye * 12 + y * 4 + x;
                    tile.ReadPixels(new Rect((full.width-side)*x/3, (full.height-side)*y/2, side, side), 0, 0, false);
                    Color32[] image = tile.GetPixels32();
                    if (mode == "stock") control[index] = image;
                    ComparePixels(file, mode + "-" + (y*4+x), views[eye], control[index], image);
                }
            }
        }

        private static void FullDenseImage(Camera camera, View[] views, RenderTexture full,
            Texture2D image, StreamWriter file, Color32[][] control, string mode)
        {
            foreach (View view in views)
            {
                if (view.frame != 3551) continue;
                Draw(camera, view, full);
                RenderTexture.active = full;
                image.ReadPixels(new Rect(0, 0, full.width, full.height), 0, 0, false);
                Color32[] pixels = image.GetPixels32();
                if (mode == "stock") control[view.eye] = pixels;
                ComparePixels(file, mode, view, control[view.eye], pixels);
            }
        }

        private void Restore()
        {
            foreach (Entry e in entries)
            {
                if (e.source) e.source.enabled = true;
                if (e.proxy)
                {
                    e.proxy.enabled = false;
                    // Collect newly allocated combined meshes even if Combine failed.
                    Mesh mesh = e.filter ? e.filter.sharedMesh : null;
                    if (mesh && !stockMeshes.ContainsKey(mesh)) combinedMeshes[mesh] = true;
                    UnityObject.Destroy(e.proxy.gameObject);
                }
            }
            foreach (Mesh mesh in combinedMeshes.Keys) if (mesh) UnityObject.Destroy(mesh);
            foreach (Mesh mesh in bakedMeshes) if (mesh) UnityObject.Destroy(mesh);
        }

        private static View[] LoadViews(string dir, Matrix4x4 projection)
        {
            string[] rows = File.ReadAllLines(Path.Combine(dir, "mesh-views.csv"));
            if (rows.Length < 4 || rows.Length > 12 || rows.Length % 2 != 0)
                throw new InvalidOperationException("Expected bounded stereo views");
            var views = new View[rows.Length];
            for (int i = 0; i < views.Length; ++i)
            {
                string[] parts = rows[i].Split(',');
                if (parts.Length != 15) throw new InvalidOperationException("Invalid replay view");
                float[] v = new float[parts.Length];
                for (int j = 0; j < v.Length; ++j)
                {
                    v[j] = Single.Parse(parts[j], CultureInfo.InvariantCulture);
                    if (Single.IsNaN(v[j]) || Single.IsInfinity(v[j])) throw new InvalidOperationException("Invalid replay number");
                }
                if (v[1] != i % 2 || v[11] <= 0 || v[12] <= 0 || v[13] * (2 * (i % 2) - 1) <= 0)
                    throw new InvalidOperationException("Invalid replay eye or projection");
                Matrix4x4 optical = projection;
                optical.m00 = v[11]; optical.m11 = v[12]; optical.m02 = v[13]; optical.m12 = v[14];
                views[i] = new View { frame = (int)v[0], eye = (int)v[1],
                    position = new Vector3(v[2], v[3], v[4]),
                    rotation = Quaternion.LookRotation(new Vector3(v[5], v[6], v[7]), new Vector3(v[8], v[9], v[10])),
                    projection = optical };
                if (i % 2 != 0 && views[i].frame != views[i-1].frame)
                    throw new InvalidOperationException("Mismatched stereo source");
            }
            return views;
        }

        internal static void Draw(Camera camera, View view, RenderTexture target)
        {
            camera.targetTexture = target;
            camera.aspect = (float)target.width / target.height;
            camera.transform.position = view.position;
            camera.transform.rotation = view.rotation;
            camera.ResetWorldToCameraMatrix();
            camera.projectionMatrix = view.projection;
            camera.Render();
        }

        internal static void ComparePixels(StreamWriter output, string mode, View view, Color32[] control, Color32[] pixels)
        {
            if (control.Length != pixels.Length) throw new InvalidOperationException("Pixel count mismatch");
            long sum = 0;
            int exact = 0, above4 = 0, above16 = 0, maximum = 0;
            for (int i = 0; i < pixels.Length; ++i)
            {
                Color32 p = pixels[i], c = control[i];
                int r = Math.Abs(p.r - c.r), g = Math.Abs(p.g - c.g), b = Math.Abs(p.b - c.b);
                int largest = Math.Max(r, Math.Max(g, b));
                sum += r + g + b;
                if (largest == 0) exact++;
                if (largest > 4) above4++;
                if (largest > 16) above16++;
                maximum = Math.Max(maximum, largest);
            }
            output.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6},{7},{8:R}",
                mode, view.frame, view.eye, pixels.Length, exact, above4, above16, maximum, sum / (3.0 * pixels.Length)));
        }

        private static void Measure(Camera camera, View[] views, RenderTexture full, RenderTexture small,
            Texture2D cpu, StreamWriter cost, StreamWriter pixels, Color32[][] control, string mode,
            StreamWriter gpu, string images, int pairs)
        {
            for (int start = 0; start < views.Length; start += 2)
            {
                bool profile = false;
                try
                {
                    for (int pair = -2; pair < pairs; ++pair)
                    {
                        if (pair == 0 && gpu != null) profile = OfflineQueryBegin() == 1;
                        for (int eye = start; eye < start + 2; ++eye)
                        {
                            long begin = Timeline.Now(), cycles = Timeline.Cycles();
                            Draw(camera, views[eye], full);
                            long end = Timeline.Now(), used = Timeline.Cycles() - cycles;
                            cost.WriteLine("{0},{1},{2},{3},{4},{5},{6}", mode, views[eye].frame, pair, views[eye].eye,
                                begin, end, used);
                        }
                    }
                }
                finally { if (profile) OfflineQueryEnd(); }
                // Drain this group's work only after the timed draws. This
                // measures outstanding completion latency, not GPU busy time.
                RenderTexture.active = full;
                long drain = Timeline.Now(), drainCycles = Timeline.Cycles();
                cpu.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                cost.WriteLine("{0},{1},-3,-1,{2},{3},{4}", mode, views[start].frame,
                    drain, Timeline.Now(), Timeline.Cycles() - drainCycles);
                if (gpu != null)
                {
                    long span=0, count=0;
                    int valid=profile ? OfflineQueryRead(out span,out count) : 0;
                    gpu.WriteLine("{0},{1},{2},{3},{4},{5}",mode,views[start].frame,pairs,valid,span,count);
                }
                for (int eye = start; eye < start + 2; ++eye)
                {
                    Draw(camera, views[eye], small);
                    RenderTexture.active = small;
                    cpu.ReadPixels(new Rect(0, 0, small.width, small.height), 0, 0, false);
                    Color32[] image = cpu.GetPixels32();
                    if (mode == "stock") control[eye] = image;
                    ComparePixels(pixels, mode, views[eye], control[eye], image);
                    if (images != null && (views[eye].frame == 1363 || views[eye].frame == 3551))
                        WriteImage(images, mode, views[eye], image, small.width, small.height);
                }
            }
        }

        private static void WriteImage(string dir,string mode,View view,Color32[] pixels,int width,int height)
        {
            string path=Path.Combine(dir,mode+"-"+view.frame+"-"+view.eye+".ppm");
            using(FileStream stream=new FileStream(path,FileMode.CreateNew))
            {
                byte[] header=System.Text.Encoding.ASCII.GetBytes("P6\n"+width+" "+height+"\n255\n");
                stream.Write(header,0,header.Length);
                byte[] row=new byte[width*3];
                for(int y=height-1;y>=0;--y){
                    for(int x=0;x<width;++x){
                        Color32 c=pixels[y*width+x];row[3*x]=c.r;row[3*x+1]=c.g;row[3*x+2]=c.b;
                    }
                    stream.Write(row,0,row.Length);
                }
            }
        }

        internal static bool VerifyStudyContinuation()
        {
            return BatchStudy.VerifyContinuation();
        }

        internal static void Run(Camera main, Renderer tint, string dir, Assembly game)
        {
            var proof = new MeshProof();
            bool offline = Environment.GetEnvironmentVariable("SHELTERVR_OFFLINE") == "1";
            bool direct = offline && Environment.GetEnvironmentVariable("SHELTERVR_MESH_DIRECT") == "1";
            bool deform = offline && Environment.GetEnvironmentVariable("SHELTERVR_MESH_DEFORM") == "1";
            string study = offline ? Environment.GetEnvironmentVariable("SHELTERVR_MESH_STUDY") : null;
            bool studying = direct && !String.IsNullOrEmpty(study);
            if(studying)
            {
                Type windType = game.GetType("Wind",true);
                FieldInfo windTime = windType.GetField("_time",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
                foreach(UnityObject wind in UnityObject.FindObjectsOfType(windType))
                    Evidence.Write("study wind frame={0} game={1:R} windTime={2:R}",Time.frameCount,Time.time,windTime.GetValue(wind));
            }
            bool fullPixels = direct || deform;
            View[] views = LoadViews(dir, main.projectionMatrix);
            var audit = new VisibilityAudit(game);
            GameObject owner = new GameObject("ShelterVR desktop mesh proof");
            RenderTexture full = null, small = null, saved = RenderTexture.active;
            Texture2D cpu = null, tile = null, nativeImage = null;
            bool hide = tint && tint.enabled;
            try
            {
                Camera camera = (Camera)owner.AddComponent(typeof(Camera));
                camera.CopyFrom(main);
                camera.enabled = false;
                camera.layerCullDistances = main.layerCullDistances;
                camera.layerCullSpherical = main.layerCullSpherical;
                camera.useOcclusionCulling = false;
                camera.rect = new Rect(0, 0, 1, 1);
                full = new RenderTexture(4164, 4244, 24, RenderTextureFormat.ARGB32);
                small = new RenderTexture(1041, 1061, 24, RenderTextureFormat.ARGB32);
                if (!full.Create() || !small.Create() || full.width != 4164 || full.height != 4244 ||
                    small.width != 1041 || small.height != 1061) throw new InvalidOperationException("Proof targets failed");
                cpu = new Texture2D(small.width, small.height, TextureFormat.RGB24, false);
                if (fullPixels) tile = new Texture2D(192, 192, TextureFormat.RGB24, false);
                if (direct) nativeImage = new Texture2D(full.width, full.height, TextureFormat.RGB24, false);
                if (hide) tint.enabled = false;
                using (StreamWriter inventory = new StreamWriter(Path.Combine(dir, "mesh-inventory.csv")))
                using (StreamWriter cost = new StreamWriter(Path.Combine(dir, "mesh-cost.csv")))
                using (StreamWriter pixels = new StreamWriter(Path.Combine(dir, "mesh-pixels.csv")))
                using (StreamWriter gpu = offline ? new StreamWriter(Path.Combine(dir, "mesh-gpu.csv")) : null)
                using (StreamWriter nativePixels = fullPixels ? new StreamWriter(Path.Combine(dir, "mesh-native-pixels.csv")) : null)
                using (StreamWriter densePixels = direct ? new StreamWriter(Path.Combine(dir, "mesh-dense-pixels.csv")) : null)
                {
                    if (study == "Visibility" || study == "VisibilityBatch" || study == "VisibilityEarly" || study == "VisibilityCombine")
                    {
                        VisibilityProof.Run(main, camera, views, full, small, cpu, dir, study == "VisibilityBatch",nativeImage,study == "VisibilityCombine" ? Environment.GetEnvironmentVariable("SHELTERVR_VISIBILITY_VARIANT") : null);
                        audit.Observe("after-visibility-proof", false);
                        return;
                    }
                    proof.inventory = inventory;
                    cost.WriteLine("mode,source,pair,eye,begin,end,cycles");
                    pixels.WriteLine("mode,source,eye,total,exact,above4,above16,max,meanRGB");
                    var control = new Color32[views.Length][];
                    var nativeControl = fullPixels ? new Color32[views.Length*12][] : null;
                    var denseControl = direct ? new Color32[2][] : null;
                    string images = fullPixels ? Path.Combine(dir, "images") : null;
                    if (images != null) Directory.CreateDirectory(images);
                    if (gpu != null) gpu.WriteLine("mode,source,pairs,valid,gpuSpanNs,vertices");
                    if (nativePixels != null) nativePixels.WriteLine("mode,source,eye,total,exact,above4,above16,max,meanRGB");
                    if (densePixels != null) densePixels.WriteLine("mode,source,eye,total,exact,above4,above16,max,meanRGB");
                    Action<string> measure = delegate(string mode) {
                        Measure(camera, views, full, small, cpu, cost, pixels, control, mode, gpu, images,
                            study == "Verify" || study == "VerifyExpanded" || study == "LargeRoots" ? 18 : 6);
                        if (fullPixels && !studying) NativeSamples(camera, views, full, tile, nativePixels, nativeControl, mode);
                        if (direct && !studying && (mode == "stock" || mode == "stock-repeat" || mode == "walls-only"))
                            FullDenseImage(camera, views, full, nativeImage, densePixels, denseControl, mode);
                    };
                    UnityObject[] renderers = UnityObject.FindObjectsOfType(typeof(Renderer));
                    if (studying)
                    {
                        Renderer[] original = Array.ConvertAll(renderers, delegate(UnityObject item) { return item as Renderer; });
                        new BatchStudy(original,dir,inventory,camera,full,nativeImage,tile,views,study).Run(measure);
                    }
                    else measure("stock");
                    if (!studying && direct)
                    {
                        Renderer[] original = Array.ConvertAll(renderers, delegate(UnityObject item) { return item as Renderer; });
                        camera.useOcclusionCulling = true;
                        measure("stock-baked");
                        camera.useOcclusionCulling = false;
                        measure("stock-repeat");
                        if (proof.BatchOriginals(original, 10, "walls", null)) measure("walls-only");
                        if (Environment.GetEnvironmentVariable("SHELTERVR_MESH_WALLS") != "1")
                        {
                            if (proof.BatchOriginals(original, 10, "Rocks", "Custom/DiffuseSimpleLighting")) measure("rock-simple");
                            if (proof.BatchOriginals(original, 10, "Rocks", "Custom/DiffuseSimpleLightingShaded")) measure("rock-shaded");
                            if (proof.BatchOriginals(original, 10, "Rocks", "Diffuse Simple Cutout")) measure("rock-cutout");
                            if (proof.BatchOriginals(original, 0, "Trees_Brush", null)) measure("trees-brush");
                        }
                        measure("direct-repeat");
                        foreach (var e in proof.rejected) inventory.WriteLine("rejected,{0},{1}", e.Key, e.Value);
                    }
                    else if (!studying && deform)
                    {
                        long begin = Timeline.Now();
                        foreach (UnityObject item in renderers)
                            if (item is SkinnedMeshRenderer) proof.Prepare(item as Renderer, true);
                        inventory.WriteLine("frozen,{0},{1},{2}", proof.skins, proof.vertices, Timeline.Now()-begin);
                        foreach (var e in proof.rejected) inventory.WriteLine("rejected,{0},{1}", e.Key, e.Value);
                        proof.Select(true, false);
                        measure("frozen");
                        if (proof.Combine(false)) measure("frozen-batch");
                        if (proof.Combine(true)) measure("frozen-wind-batch");
                        proof.Select(false, false);
                        measure("restored");
                    }
                    else if (!studying)
                    {
                        foreach (UnityObject item in renderers)
                            if (item is SkinnedMeshRenderer) proof.Prepare(item as Renderer, false);
                        foreach (UnityObject item in renderers)
                            if (item is MeshRenderer) proof.Prepare(item as Renderer, false);
                        inventory.WriteLine("total,{0},{1},{2}", proof.skins, proof.regular, proof.vertices);
                        foreach (var e in proof.rejected) inventory.WriteLine("rejected,{0},{1}", e.Key, e.Value);

                        // Compare identical geometry and transforms before combining.
                        proof.Select(true, false);
                        measure("skin");
                        proof.Select(true, true);
                        measure("proxy");
                        bool combined = false;
                        try { combined = proof.Combine(false); }
                        catch (Exception error) { Evidence.Write("mesh batch unavailable {0}", error.Message); }
                        if (combined) measure("batch");
                        bool wind = false;
                        try { wind = proof.Combine(true); }
                        catch (Exception error) { Evidence.Write("wind batch unavailable {0}", error.Message); }
                        if (wind) measure("wind-batch");
                        proof.Select(false, false);
                        measure("restored");
                    }
                    camera.targetTexture = null;
                }
            }
            finally
            {
                Camera camera = owner.GetComponent(typeof(Camera)) as Camera;
                if (camera) camera.targetTexture = null;
                proof.Restore();
                if (hide && tint) tint.enabled = true;
                RenderTexture.active = saved;
                if (full) { full.Release(); UnityObject.Destroy(full); }
                if (small) { small.Release(); UnityObject.Destroy(small); }
                if (cpu) UnityObject.Destroy(cpu);
                if (tile) UnityObject.Destroy(tile);
                if (nativeImage) UnityObject.Destroy(nativeImage);
                UnityObject.Destroy(owner);
            }
            audit.Observe("after-mesh-proof", false);
        }
    }
}
