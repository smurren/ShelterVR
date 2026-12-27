using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using Obj = UnityEngine.Object;
using View = ShelterVR.G1B.MeshProof.View;

namespace ShelterVR.G1B
{
    // Only added in the isolated desktop study, after timed rendering.
    public sealed class VisibilityVisit : MonoBehaviour
    {
        internal static int pass;
        internal static Camera owner;
        internal int seen;
        private void OnWillRenderObject()
        {
            if (Camera.current == owner) seen = pass;
        }
    }

    public sealed class VisibilityClock : MonoBehaviour
    {
        internal long begin, ready;
        private void OnPreCull() { begin = Timeline.Now(); }
        private void OnPreRender() { ready = Timeline.Now(); }
    }

    internal sealed class VisibilityProof
    {
        internal static void Pixels(string stage, RenderTexture source)
        {
            if(!MotionProof.MirrorTest) throw new InvalidOperationException("Offline mirror proof only");
            string dir=Environment.GetEnvironmentVariable("SHELTERVR_G3_RUN");
            int w=source?source.width:UnityEngine.Screen.width, h=source?source.height:UnityEngine.Screen.height;
            RenderTexture saved=RenderTexture.active;
            Texture2D cpu=new Texture2D(w,128,TextureFormat.ARGB32,false);
            try
            {
                RenderTexture.active=source;
                using(FileStream f=File.Create(Path.Combine(dir,"mirror-"+MotionProof.MirrorSample+"-"+stage+".rgba")))
                {
                    byte[] raw=new byte[w*128*4];
                    for(int y=0;y<h;y+=128)
                    {
                        int n=Math.Min(128,h-y);
                        cpu.ReadPixels(new Rect(0,y,w,n),0,0,false);
                        Color32[] colors=cpu.GetPixels32();
                        for(int j=0,k=0;j<n*w;j++)
                        {
                            Color32 p=colors[j];
                            raw[k++]=p.r; raw[k++]=p.g; raw[k++]=p.b; raw[k++]=p.a;
                        }
                        f.Write(raw,0,n*w*4);
                    }
                }
            }
            finally { RenderTexture.active=saved; UnityEngine.Object.Destroy(cpu); }
        }

        private Camera main, shared, right;
        private RenderTexture full, small;
        private Texture2D cpu, nativeImage;
        private StreamWriter cost, pixels, visits;
        private float[] distances;
        private Matrix4x4 lens;
        private bool baked;
        private string label="";
        private List<Renderer> toggle;
        private long toggleTicks, toggleCycles;
        private readonly Dictionary<Camera,VisibilityClock> clocks = new Dictionary<Camera,VisibilityClock>();
        private readonly List<Renderer> objects = new List<Renderer>();
        private readonly List<VisibilityVisit> probes = new List<VisibilityVisit>();
        private readonly List<Renderer> removed = new List<Renderer>();

        private void Clock(Camera camera)
        {
            clocks.Add(camera,(VisibilityClock)camera.gameObject.AddComponent(typeof(VisibilityClock)));
        }

        private void Configure(Camera camera, bool occlusion)
        {
            camera.CopyFrom(main);
            camera.enabled = false;
            camera.layerCullDistances = distances;
            camera.layerCullSpherical = main.layerCullSpherical;
            camera.depthTextureMode = main.depthTextureMode;
            camera.useOcclusionCulling = occlusion;
            camera.rect = new Rect(0,0,1,1);
        }

        private Color32[] Read()
        {
            return Read(cpu,small);
        }

        private Color32[] Read(Texture2D buffer, RenderTexture target)
        {
            if(target!=full) Graphics.Blit(full,target);
            return Read(buffer,target,new Rect(0,0,target.width,target.height));
        }

        internal static Color32[] Read(Texture2D buffer, RenderTexture target,Rect region)
        {
            RenderTexture.active=target;
            buffer.ReadPixels(region,0,0,false);
            return buffer.GetPixels32();
        }

        private void RestoreMain(Vector3 pos, Quaternion rot, float aspect)
        {
            main.targetTexture = null;
            main.aspect = aspect;
            main.transform.position = pos;
            main.transform.rotation = rot;
            main.ResetWorldToCameraMatrix();
            main.ResetProjectionMatrix();
            main.useOcclusionCulling = baked;
        }

        // Each timing group holds simulation and materials fixed. Read the
        // query and compare reduced images only after the last timed draw.
        private void Draw(Camera camera, View view, bool automatic)
        {
            if(!automatic) { MeshProof.Draw(camera,view,full); return; }
            camera.targetTexture=full;
            camera.aspect=lens.m11/lens.m00;
            camera.transform.position=view.position;
            camera.transform.rotation=view.rotation;
            camera.ResetWorldToCameraMatrix();
            camera.ResetProjectionMatrix();
            Matrix4x4 current=camera.projectionMatrix;
            for(int i=0;i<16;i++) if(Mathf.Abs(current[i]-lens[i])>.00001f)
                throw new InvalidOperationException("Automatic stock lens differs");
            camera.Render();
        }

        private void Measure(string mode, View a, View b, bool occlusion, Color32[][] control)
        {
            bool stock = mode == "main" || mode == "automatic", split = mode == "separate";
            Vector3 pos = main.transform.position;
            Quaternion rot = main.transform.rotation;
            float aspect = main.aspect;
            if (stock) main.useOcclusionCulling = occlusion;
            else { Configure(shared,occlusion); Configure(right,occlusion); }
            const int pairs=8;
            long[] spans=new long[2*pairs], cycles=new long[2*pairs], prepare=new long[2*pairs];
            bool query=false;
            long ns=0, vertices=0;
            try
            {
                for(int j=-2;j<pairs;j++)
                {
                    if(j==0) query=MeshProof.OfflineQueryBegin()==1;
                    long pairStart=Timeline.Now(), pairCycles=Timeline.Cycles();
                    if(toggle!=null) foreach(Renderer r in toggle)r.enabled=false;
                    toggleTicks=Timeline.Now()-pairStart;
                    toggleCycles=Timeline.Cycles()-pairCycles;
                    for(int i=0;i<2;i++)
                    {
                        Camera camera=stock ? main : (split && i==1 ? right : shared);
                        VisibilityClock clock=clocks[camera];
                        long start=Timeline.Now(), c=Timeline.Cycles();
                        if(i==0 && mode=="copy") Configure(shared,occlusion);
                        Draw(camera,i==0 ? a : b,mode=="automatic");
                        if(j<0) continue;
                        int k=j*2+i;
                        cycles[k]=Timeline.Cycles()-c;
                        spans[k]=Timeline.Now()-start;
                        if(clock.begin<start || clock.ready<clock.begin || camera.useOcclusionCulling!=occlusion)
                            throw new InvalidOperationException("Visibility callback mismatch");
                        prepare[k]=clock.ready-clock.begin;
                    }
                    if(toggle!=null)
                    {
                        long start=Timeline.Now(), c=Timeline.Cycles();
                        foreach(Renderer r in toggle)r.enabled=true;
                        if(j>=0)
                        {
                            spans[j*2]+=toggleTicks+Timeline.Now()-start;
                            cycles[j*2]+=toggleCycles+Timeline.Cycles()-c;
                        }
                    }
                }
                if(!query || MeshProof.OfflineQueryEnd()!=1) throw new InvalidOperationException("GPU query");
                query=false;
                RenderTexture.active=full;
                cpu.ReadPixels(new Rect(0,0,1,1),0,0,false);
                if(MeshProof.OfflineQueryRead(out ns,out vertices)!=1) throw new InvalidOperationException("GPU result");
                for(int k=0;k<spans.Length;k++)
                    cost.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}",a.frame,label+mode,occlusion?1:0,
                        k/2,k%2,spans[k],cycles[k],prepare[k],ns/pairs,vertices/pairs);
                if(toggle!=null)foreach(Renderer r in toggle)r.enabled=false;
                for(int i=0;i<2;i++)
                {
                    View view=i==0?a:b;
                    Camera camera=stock?main:(split && i==1 ? right:shared);
                    Draw(camera,view,mode=="automatic");
                    Color32[] image=Read();
                    if(control[i]==null) control[i]=image;
                    MeshProof.ComparePixels(pixels,label+mode+(occlusion?"-on":"-off"),view,control[i],image);
                }
            }
            finally
            {
                if(query){MeshProof.OfflineQueryEnd();MeshProof.OfflineQueryRead(out ns,out vertices);}
                if(toggle!=null)foreach(Renderer r in toggle)r.enabled=true;
                if(stock) RestoreMain(pos,rot,aspect);
            }
        }

        private void Attach()
        {
            foreach(Obj item in Obj.FindObjectsOfType(typeof(Renderer)))
            {
                Renderer r=(Renderer)item;
                if(!r.enabled || (main.cullingMask & (1<<r.gameObject.layer))==0) continue;
                objects.Add(r);
                probes.Add((VisibilityVisit)r.gameObject.AddComponent(typeof(VisibilityVisit)));
            }
            Evidence.Write("visibility renderer candidates={0}",objects.Count);
        }

        private long Submit(Camera camera, View view)
        {
            if (MeshProof.OfflineQueryBegin()!=1) throw new InvalidOperationException("Visit query");
            try { MeshProof.Draw(camera,view,full); }
            finally { MeshProof.OfflineQueryEnd(); }
            long span, vertices;
            if(MeshProof.OfflineQueryRead(out span,out vertices)!=1) throw new InvalidOperationException("Visit result");
            return vertices;
        }

        private List<int> Visit(View view, string mode, Camera camera, bool occlusion)
        {
            Configure(camera,occlusion);
            VisibilityVisit.owner=camera;
            ++VisibilityVisit.pass;
            long vertices=Submit(camera,view);
            List<int> visible=new List<int>();
            Matrix4x4 m=camera.worldToCameraMatrix;
            Vector3 x=m.MultiplyVector(Vector3.right), y=m.MultiplyVector(Vector3.up),
                z=m.MultiplyVector(Vector3.forward);
            float det=Vector3.Dot(Vector3.Cross(x,y),z);
            float err=Mathf.Abs(det+1)+Mathf.Abs(x.magnitude-1)+Mathf.Abs(y.magnitude-1)+Mathf.Abs(z.magnitude-1)
                +Mathf.Abs(Vector3.Dot(x,y))+Mathf.Abs(Vector3.Dot(y,z))+Mathf.Abs(Vector3.Dot(x,z));
            if(err>.0001f || m.MultiplyPoint3x4(view.position).magnitude>.001f)
                throw new InvalidOperationException("Non-rigid eye");
            Plane[] planes=GeometryUtility.CalculateFrustumPlanes(camera);
            int count=0, behind=0, outside=0, inside=0, skins=0, batched=0;
            for(int i=0;i<objects.Count;i++)
            {
                Renderer r=objects[i];
                Bounds box=r.bounds;
                bool seen=probes[i].seen==VisibilityVisit.pass;
                bool overlaps=GeometryUtility.TestPlanesAABB(planes,box);
                if(overlaps) inside++;
                if(!seen)continue;
                visible.Add(i);
                ++count;
                if(!overlaps)outside++;
                if(m.MultiplyPoint3x4(box.center).z>box.extents.magnitude)behind++;
                if(r is SkinnedMeshRenderer) skins++;
                if(r.isPartOfStaticBatch) batched++;
                visits.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8}",view.frame,view.eye,label+mode,
                    r.GetInstanceID(),r.gameObject.layer,overlaps?1:0,r.GetType().Name,r.isPartOfStaticBatch?1:0,
                    box.extents.magnitude);
            }
            Evidence.Write("submitted frame={0} eye={1} mode={2} vertices={3}",view.frame,view.eye,label+mode,vertices);
            Evidence.Write("visit frame={0} eye={1} mode={2} seen={3} inside={4} outside={5} behind={6} skin={7} batched={8} err={9:R}",
                view.frame,view.eye,label+mode,count,inside,outside,behind,skins,batched,err);
            return visible;
        }

        private void Compare(View[] views)
        {
            Evidence.Write("visibility stock mask={0} occlusion={1} near={2} far={3} lens={4:R},{5:R} spherical={6} range={7},{8} depth={9}",
                main.cullingMask,baked,main.nearClipPlane,main.farClipPlane,lens.m00,lens.m11,main.layerCullSpherical,
                distances[11],distances[12],main.depthTextureMode);
            Clock(main); Clock(shared); Clock(right);
            for(int j=0;j<views.Length;j+=2)
            {
                View a=views[j],b=views[j+1];
                Color32[][] control=new Color32[2][];
                foreach(bool on in new bool[]{false,true})
                    foreach(string mode in new string[]{"main","copy","reuse","separate"})
                        Measure(mode,a,b,on,control);
                View flat=a;
                flat.projection=lens;
                flat.frame=-a.frame;
                View second=flat; second.eye=1;
                control=new Color32[2][];
                foreach(bool on in new bool[]{false,true})
                    foreach(string mode in new string[]{"automatic","main","copy"})
                        Measure(mode,flat,second,on,control);
            }
            bool edge=Environment.GetEnvironmentVariable("SHELTERVR_EDGE_VIEWS")=="1";
            if(edge && (views.Length!=12 || views[7].frame!=270 || views[7].eye!=1))
                throw new InvalidOperationException("Missing edge replay target");
            bool early=Environment.GetEnvironmentVariable("SHELTERVR_MESH_STUDY")=="VisibilityEarly";
            if(early || edge)
                foreach(View view in views)
                {
                    Configure(shared,false);
                    MeshProof.Draw(shared,view,full);
                    Color32[] reference=Read(nativeImage,full);
                    Configure(shared,true);
                    MeshProof.Draw(shared,view,full);
                    MeshProof.ComparePixels(pixels,early?"early-full-baked":"original-full-baked",view,reference,Read(nativeImage,full));
                }
            Attach();
            bool[][] hidden=new bool[views.Length][];
            for(int j=0;j<views.Length;j+=2)
            {
                View a=views[j],b=views[j+1];
                List<int> leftSet=Visit(a,"left",shared,false);
                List<int> rightSet=Visit(b,"right",shared,false);
                View changed=a; changed.projection.m02+=.4f;
                Visit(changed,"shift",shared,false);
                Visit(b,"after",shared,false);
                Visit(b,"independent",right,false);
                for(int i=j;i<=j+1;i++)
                {
                    hidden[i]=new bool[objects.Count];
                    foreach(int k in i==j?leftSet:rightSet)hidden[i][k]=true;
                    foreach(int k in Visit(views[i],"baked",shared,true))hidden[i][k]=false;
                }
                Visit(changed,"bakedShift",shared,true);
                Visit(b,"bakedAfter",shared,true);
                Visit(b,"bakedIndependent",right,true);
            }
            // Do all baked passes before any mutation. Changing renderer.enabled
            // can unregister static objects from the stock visibility system.
            VisibilityVisit.owner=null;
            if(edge)TraceDifference(views[7],hidden[7]);
            else if(early)
                for(int i=0;i<views.Length;i++)
                    if(views[i].frame==4500 && views[i].eye==0)TraceDifference(views[i],hidden[i]);
            Configure(shared,false);
            for(int i=0;i<views.Length;i++)
            {
                View v=views[i];
                long before=Submit(shared,v);
                Color32[] reference=Read();
                Plane[] planes=GeometryUtility.CalculateFrustumPlanes(shared);
                foreach(string subset in new string[]{"outside","occluded"})
                {
                    try
                    {
                        for(int k=0;k<objects.Count;k++)
                        {
                            Renderer item=objects[k];
                            if(subset=="outside" ? GeometryUtility.TestPlanesAABB(planes,item.bounds) : !hidden[i][k])continue;
                            removed.Add(item);
                            item.enabled=false;
                        }
                        long after=Submit(shared,v);
                        MeshProof.ComparePixels(pixels,subset+"-disabled",v,reference,Read());
                        Evidence.Write("removed frame={0} eye={1} mode={2} count={3} before={4} after={5}",
                            v.frame,v.eye,subset,removed.Count,before,after);
                    }
                    finally {foreach(Renderer r in removed)r.enabled=true;removed.Clear();}
                }
            }
        }

        // Separate untimed route. Compare the actual submitted-view draw to a
        // second camera at that exact pose with stock visibility off, then on.
        [System.Runtime.InteropServices.DllImport("sv", CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]
        private static extern int OfflineAudioTrace(int action);

        // Untimed chapter control. Match identical world rays in the real
        // multi-material scene. A phase change selects only fire interiors.
        private void FireRays(Camera camera,View v,RenderTexture saved,Texture2D image,
            Color32[] reference,Color32[] stock)
        {
            if(v.frame!=10481)return;
            int w=full.width,h=full.height;
            List<int> samples=new List<int>();
            for(int j=2;j<h-2;j+=2)for(int i=2;i<w-2;i+=2){
                int at=i+j*w;
                Color32 a=reference[at],b=stock[at];
                if(Math.Abs(a.g-b.g)+Math.Abs(a.r-b.r)+Math.Abs(a.b-b.b)<24)continue;
                bool inside=true;
                for(int y=-1;y<=1 && inside;y++)for(int x=-1;x<=1;x++){
                    Color32 p=reference[at+x+w*y],q=stock[at+x+w*y];
                    if(p.r==q.r && p.g==q.g && p.b==q.b){inside=false;break;}
                }
                if(inside)samples.Add(at);
            }
            if(samples.Count<500)throw new InvalidOperationException("Insufficient visible fire");
            foreach(Vector3 angle in new Vector3[]{new Vector3(0,9,0),new Vector3(-6,0,0)}){
                Quaternion delta=Quaternion.Euler(angle);
                View moved=v;
                moved.rotation=v.rotation*delta;
                RenderTexture.active=saved;
                MeshProof.Draw(camera,moved,full);
                Color32[] pixels=Read(image,full);
                int n=0,big=0;
                double sum=0,baseline=0;
                Matrix4x4 p=v.projection;
                foreach(int at in samples){
                    Vector3 dir=Quaternion.Inverse(delta)*new Vector3(
                        ((at%w+.5f)*2/w-1+p.m02)/p.m00,((at/w+.5f)*2/h-1+p.m12)/p.m11,1);
                    if(dir.z<=0)continue;
                    float x=(dir.x*p.m00/dir.z-p.m02+1)*(.5f*w)-.5f;
                    float y=(dir.y*p.m11/dir.z-p.m12+1)*(.5f*h)-.5f;
                    if(x<0 || y<0 || x>=w-1 || y>=h-1)continue;
                    float dx=x-(int)x,dy=y-(int)y;
                    int start=(int)x+w*(int)y;
                    Vector3 rgb=Vector3.zero;
                    for(int j=0;j<2;j++)for(int i=0;i<2;i++){
                        Color32 c=pixels[start+i+j*w];
                        rgb+=new Vector3(c.r,c.g,c.b)*((i==0?1-dx:dx)*(j==0?1-dy:dy));
                    }
                    Color32 a=reference[at],b=stock[at];
                    float d=Mathf.Max(Mathf.Abs(a.r-rgb.x),Mathf.Max(Mathf.Abs(a.g-rgb.y),Mathf.Abs(a.b-rgb.z)));
                    sum+=d;if(d>16)big++;
                    baseline+=Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
                    ++n;
                }
                Evidence.Write("fire rays eye={0} degrees={1} n={2} mean={3} large={4} referenceDelta={5}",
                    v.eye,angle,n,sum/n,big,baseline/n);
                if(n<500)throw new InvalidOperationException("No common fire rays");
            }
        }

        // Offline only. Show that the correction changes just the reference
        // coordinates. Matching them to this eye must reconstruct stock RGB.
        private void FirePixels(Camera camera, View view, RenderTexture saved, Texture2D image,
            string dir, Color32[] corrected)
        {
            Material mat=FireSurface.Surface;
            Shader replacement=mat.shader;
            Vector4 u=mat.GetVector("_AnchorU"),w=mat.GetVector("_AnchorV");
            string file=Path.Combine(dir,"fire.csv");
            bool header=!File.Exists(file);
            using(StreamWriter output=new StreamWriter(file,true)){
                if(header)output.WriteLine("mode,frame,eye,total,exact,above4,above16,max,mean");
                foreach(int test in new int[]{19,20}){
                    if(OfflineAudioTrace(test)!=1)throw new InvalidOperationException("Single particle control");
                    try{
                        RenderTexture.active=saved;
                        MeshProof.Draw(camera,view,full);
                    }finally{OfflineAudioTrace(11);}
                    MeshProof.ComparePixels(output,test==19?"stock-gradient":"stock-mesh",view,corrected,Read(image,full));
                }
                try{
                    mat.shader=FireSurface.Original;
                    RenderTexture.active=saved;
                    MeshProof.Draw(camera,view,full);
                    Color32[] stock=Read(image,full);
                    MeshProof.ComparePixels(output,"phase-change",view,corrected,stock);
                    mat.shader=replacement;
                    FireSurface.Set(view.projection*camera.worldToCameraMatrix);
                    RenderTexture.active=saved;
                    MeshProof.Draw(camera,view,full);
                    MeshProof.ComparePixels(output,"matched-phase",view,stock,Read(image,full));
                    mat.SetVector("_AnchorU",u);mat.SetVector("_AnchorV",w);
                    FireRays(camera,view,saved,image,corrected,stock);
                }finally{
                    mat.shader=replacement;
                    mat.SetVector("_AnchorU",u);mat.SetVector("_AnchorV",w);
                    RenderTexture.active=saved;
                    MeshProof.Draw(camera,view,full);
                }
                MeshProof.ComparePixels(output,"restored",view,corrected,Read(image,full));
            }
        }

        // Reuse the exact input quaternion. Reading a normalized transform
        // back and setting it again can move distant silhouette pixels.
        internal static void Moving(Camera source, RenderTexture target, string dir, int tick, int index,
            Quaternion original,NightCover cover)
        {
            if(!source.useOcclusionCulling || target.width!=4164 || target.height!=4244 ||
                Environment.GetEnvironmentVariable("SHELTERVR_OFFLINE")!="1")
                throw new InvalidOperationException("Expected isolated full-size baked motion");
            RenderTexture saved=RenderTexture.active;
            GameObject owner=new GameObject("Moving visibility control");
            Camera copy=(Camera)owner.AddComponent(typeof(Camera));
            Texture2D image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                copy.CopyFrom(source);
                copy.enabled=false;
                copy.layerCullDistances=source.layerCullDistances;
                copy.layerCullSpherical=source.layerCullSpherical;
                View v=new View { frame=tick, eye=index, position=source.transform.position,
                    rotation=original,projection=source.projectionMatrix };
                var proof=new VisibilityProof {full=target};
                string file=Path.Combine(dir,"moving.csv");
                bool header=!File.Exists(file);
                using(StreamWriter output=new StreamWriter(file,true))
                {
                    if(header)output.WriteLine("mode,frame,eye,total,exact,above4,above16,max,mean");
                    Color32[] actual=proof.Read(image,target);
                    bool particles=Environment.GetEnvironmentVariable("SHELTERVR_PACKED_FOAM")=="1";
                    copy.useOcclusionCulling=particles;
                    if(particles && OfflineAudioTrace(10)!=1)throw new InvalidOperationException("Missing stock particle control");
                    try {
                        RenderTexture.active=saved;
                        MeshProof.Draw(copy,v,target);
                    } finally {
                        if(particles && OfflineAudioTrace(11)!=1)throw new InvalidOperationException("Missing packed particle control");
                    }
                    Color32[] baseline=proof.Read(image,target);
                    MeshProof.ComparePixels(output,particles?"motion-stock":"motion-open",v,actual,baseline);
                    copy.useOcclusionCulling=true;
                    RenderTexture.active=saved;
                    MeshProof.Draw(copy,v,target);
                    Color32[] repeat=proof.Read(image,target);
                    MeshProof.ComparePixels(output,"motion-repeat",v,actual,repeat);
                    // Keep the production-to-copy residual above. Compare the two
                    // kernels independently on the same camera with identical state.
                    if(particles)MeshProof.ComparePixels(output,"motion-kernel",v,baseline,repeat);

                    if(cover!=null && (cover.vertexTrial || cover.GeometryTrial)){
                        // Keep visibility equality strict. Measure the intentional
                        // lighting alternative on a separate unoccluded replay.
                        if(cover.GeometryTrial)cover.ReferenceGeometry(true);
                        if(cover.rangeTrial)cover.ReferenceRange(true);else if(!cover.GeometryTrial)cover.OriginalLights(true);
                        try {
                            RenderTexture.active=saved;
                            MeshProof.Draw(copy,v,target);
                            Color32[] reference=proof.Read(image,target);
                            if(ChapterProof.Active && cover.HasPlants &&
                               Environment.GetEnvironmentVariable("SHELTERVR_MEADOW")!="0"){
                                // Keep the complete stock delta. Separately measure the
                                // requested additional visibility on unbatched originals.
                                using(var range=new StreamWriter(Path.Combine(dir,"meadow.csv"),true)){
                                    MeshProof.ComparePixels(range,"stock",v,repeat,reference);
                                    try{
                                        cover.ReferencePlants(true);
                                        RenderTexture.active=saved;
                                        MeshProof.Draw(copy,v,target);
                                        Color32[] extended=proof.Read(image,target);
                                        MeshProof.ComparePixels(range,"range",v,extended,reference);
                                        reference=extended;
                                    }finally{cover.ReferencePlants(false);}
                                }
                            }
                            using(var report=new StreamWriter(Path.Combine(dir,"night-lights.csv"),true))
                                MeshProof.ComparePixels(report,cover.rangeTrial || cover.GeometryTrial?"accepted":"pixel",v,repeat,reference);
                        }finally{
                            if(cover.rangeTrial)cover.ReferenceRange(false);else if(!cover.GeometryTrial)cover.OriginalLights(false);
                            if(cover.GeometryTrial)cover.ReferenceGeometry(false);
                        }
                    }
                    if(ChapterProof.Images && FireSurface.Surface)proof.FirePixels(copy,v,saved,image,dir,repeat);
                    Evidence.Write("motion visibility tick={0} eye={1} position={2} forward={3}",
                        tick,index,v.position,v.rotation*Vector3.forward);
                }
            }
            finally
            {
                RenderTexture.active=saved;
                copy.targetTexture=null;
                Obj.DestroyImmediate(owner);
                Obj.DestroyImmediate(image);
            }
        }

        // After all baked measurements, isolate the renderer contributing to
        // the strongest changed pixel. Never reuse negatives in another pose.
        private Color32 SamplePixel(Texture2D pixel,int x,int y)
        {
            RenderTexture.active=full;
            pixel.ReadPixels(new Rect(x,y,1,1),0,0,false);
            return pixel.GetPixels32()[0];
        }

        private void TraceDifference(View v,bool[] hidden)
        {
            Configure(shared,false);
            MeshProof.Draw(shared,v,full);
            Color32[] original=Read(nativeImage,full);
            Configure(shared,true);
            MeshProof.Draw(shared,v,full);
            Color32[] culled=Read(nativeImage,full);
            int peak=0, location=0;
            int width=full.width;
            using(StreamWriter output=new StreamWriter(Path.Combine(Environment.GetEnvironmentVariable("SHELTERVR_G3_RUN"),"visibility-delta.csv")))
            {
                output.WriteLine("x,y,peak");
                for(int i=0;i<original.Length;i++)
                {
                    Color32 a=original[i], b=culled[i];
                    int delta=Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
                    if(delta>4)output.WriteLine("{0},{1},{2}",i%width,i/width,delta);
                    if(delta>peak){peak=delta;location=i;}
                }
            }
            if(peak==0)return;
            Configure(shared,false);
            var subset=new List<Renderer>();
            for(int i=0;i<hidden.Length;i++)if(hidden[i])subset.Add(objects[i]);
            int x=location%full.width, y=location/full.width;
            Texture2D pixel=new Texture2D(1,1,TextureFormat.RGB24,false);
            try
            {
                Predicate<List<Renderer>> match=delegate(List<Renderer> group)
                {
                    try
                    {
                        foreach(Renderer r in group)r.enabled=false;
                        MeshProof.Draw(shared,v,full);
                        Color32 c=SamplePixel(pixel,x,y),b=culled[location];
                        return c.r==b.r && c.g==b.g && c.b==b.b;
                    }
                    finally {foreach(Renderer r in group)r.enabled=true;}
                };
                Evidence.Write("attribution frame={0} eye={1} x={2} y={3} peak={4} hidden={5}",v.frame,v.eye,x,y,peak,subset.Count);
                if(match(new List<Renderer>()) || !match(subset)){Evidence.Write("attribution unstable or unmatched");return;}
                while(subset.Count>1)
                {
                    int half=subset.Count/2;
                    var first=subset.GetRange(0,half);
                    var second=subset.GetRange(half,subset.Count-half);
                    if(match(first))subset=first;
                    else if(match(second))subset=second;
                    else {Evidence.Write("attribution not separable");return;}
                }
                Renderer item=subset[0];
                try
                {
                    item.enabled=false;
                    MeshProof.Draw(shared,v,full);
                    Color32[] single=Read(nativeImage,full);
                    MeshProof.ComparePixels(pixels,"peak-only",v,original,single);
                    MeshProof.ComparePixels(pixels,"peak-residual",v,culled,single);
                }
                finally {item.enabled=true;}
                Evidence.Write("attribution renderer={0} id={1} type={2} shader={3} center={4} size={5} distance={6} batch={7}",
                    item.name,item.GetInstanceID(),item.GetType().Name,item.sharedMaterial?item.sharedMaterial.shader.name:"none",
                    item.bounds.center,item.bounds.size,Vector3.Distance(v.position,item.bounds.center),item.isPartOfStaticBatch);
            }
            finally {Obj.DestroyImmediate(pixel);}
        }

        private void Detach()
        {
            VisibilityVisit.owner=null;
            foreach(VisibilityVisit probe in probes)Obj.DestroyImmediate(probe);
            probes.Clear();
            objects.Clear();
        }

        private List<int> Members(View view,bool occlusion)
        {
            var ids=new List<int>();
            foreach(int index in Visit(view,occlusion?"baked":"open",shared,occlusion))
                ids.Add(objects[index].GetInstanceID());
            return ids;
        }

        private void GroupInventory(StreamWriter file,string phase)
        {
            foreach(Obj item in Obj.FindObjectsOfType(typeof(Renderer)))
            {
                Renderer r=item as Renderer;
                if(!r || !r.enabled)continue;
                MeshFilter filter=r.GetComponent(typeof(MeshFilter)) as MeshFilter;
                Mesh mesh=filter?filter.sharedMesh:null;
                Bounds b=r.bounds;
                Material mat=r.sharedMaterial;
                file.WriteLine("{0},{1},{2},{3},{4},{5},{6:R},{7:R},{8:R},{9:R},{10:R},{11:R},{12},{13}",
                    phase,r.GetInstanceID(),r.gameObject.layer,mesh?mesh.GetInstanceID():0,r.isPartOfStaticBatch?1:0,
                    mesh?mesh.vertexCount:0,b.center.x,b.center.y,b.center.z,b.size.x,b.size.y,b.size.z,
                    r.GetType().Name,mat && mat.shader?mat.shader.name.Replace(","," "):"");
            }
        }

        private void Screen(View[] views, string dir, string variant)
        {
            Clock(shared);
            Color32[][][] controls=new Color32[views.Length/2][][];
            var retained=new List<int>[views.Length];
            using(StreamWriter groups=new StreamWriter(Path.Combine(dir,"visibility-groups.csv")))
            {
                groups.WriteLine("phase,id,layer,mesh,batched,meshVertices,x,y,z,sx,sy,sz,type,shader");
                label="original-";
                GroupInventory(groups,"original");
                for(int i=0;i<views.Length;i+=2)
                {
                    controls[i/2]=new Color32[2][];
                    Measure("copy",views[i],views[i+1],false,controls[i/2]);
                    Measure("copy",views[i],views[i+1],true,controls[i/2]);
                }
                Attach();
                for(int i=0;i<views.Length;i++)
                {
                    Members(views[i],false);
                    retained[i]=Members(views[i],true);
                }
                Detach();

                long start=Timeline.Now();
                ForestBatch.ApplyVisibilityStudy(variant);
                Evidence.Write("visibility batch initialization mode={0} ticks={1}",variant,Timeline.Now()-start);
                GroupInventory(groups,variant);
                label=variant+"-";
                for(int i=0;i<views.Length;i+=2)
                {
                    Measure("copy",views[i],views[i+1],false,controls[i/2]);
                    Measure("copy",views[i],views[i+1],true,controls[i/2]);
                }
                Attach();
                var ceilings=new List<Renderer>[views.Length/2];
                for(int i=0;i<views.Length;i+=2)
                {
                    List<int> visible=Members(views[i],false);
                    Members(views[i],true);
                    foreach(int id in Members(views[i+1],false))if(!visible.Contains(id))visible.Add(id);
                    Members(views[i+1],true);
                    // Frozen-pose reference using both original baked positive
                    // sets. Never use it to make a live visibility decision.
                    visible.RemoveAll(delegate(int id){return retained[i].Contains(id)||retained[i+1].Contains(id);});
                    var hidden=new List<Renderer>();
                    foreach(Renderer r in objects)
                        if(visible.Contains(r.GetInstanceID()))hidden.Add(r);
                    ceilings[i/2]=hidden;
                }
                Detach();
                if(variant=="Expanded" || variant=="FullUnion")
                    for(int i=0;i<views.Length;i+=2)
                    {
                        List<Renderer> set=ceilings[i/2];
                        Evidence.Write("visibility union frame={0} removed={1}",views[i].frame,set.Count);
                        try
                        {
                            foreach(Renderer r in set)r.enabled=false;
                            label="union-resident-";
                            Measure("copy",views[i],views[i+1],false,controls[i/2]);
                        }
                        finally {foreach(Renderer r in set)r.enabled=true;}
                        try
                        {
                            toggle=set;
                            label="union-toggle-";
                            Measure("copy",views[i],views[i+1],false,controls[i/2]);
                        }
                        finally {toggle=null;}
                    }
                if(variant=="FullUnion")
                    for(int i=0;i<views.Length;i++)
                    {
                        View v=views[i];
                        FullUnionImage(v,ceilings[i/2],"same");
                        if(v.frame==3551 || v.frame==4500)
                        {
                            v.position+=v.rotation*new Vector3(.4f,0,.5f);
                            v.rotation=Quaternion.AngleAxis(8f,Vector3.up)*v.rotation;
                            FullUnionImage(v,ceilings[i/2],"lean-turn");
                        }
                    }
            }
            Evidence.Write("visibility combine complete variant={0}",variant);
        }

        private void FullUnionImage(View v,List<Renderer> set,string condition)
        {
            Configure(shared,false);
            MeshProof.Draw(shared,v,full);
            Color32[] reference=Read(nativeImage,full);
            try
            {
                foreach(Renderer r in set)r.enabled=false;
                MeshProof.Draw(shared,v,full);
                MeshProof.ComparePixels(pixels,"full-union-"+condition,v,reference,Read(nativeImage,full));
            }
            finally {foreach(Renderer r in set)r.enabled=true;}
        }

        internal static void Run(Camera main, Camera copy, View[] views, RenderTexture full, RenderTexture small,
            Texture2D cpu, string dir, bool batch, Texture2D nativeImage,string variant)
        {
            if(Environment.GetEnvironmentVariable("SHELTERVR_OFFLINE")!="1") throw new InvalidOperationException();
            if(batch)ForestBatch.ApplyForest();
            GameObject owner=new GameObject("Independent visibility reference");
            Camera right=(Camera)owner.AddComponent(typeof(Camera)); right.enabled=false;
            VisibilityProof proof=new VisibilityProof {main=main, shared=copy, right=right, full=full,
                small=small,cpu=cpu,nativeImage=nativeImage,distances=main.layerCullDistances,lens=main.projectionMatrix,baked=main.useOcclusionCulling};
            try
            {
                using(StreamWriter cost=new StreamWriter(Path.Combine(dir,"visibility-cost.csv")))
                using(StreamWriter pixels=new StreamWriter(Path.Combine(dir,"visibility-pixels.csv")))
                using(StreamWriter visits=new StreamWriter(Path.Combine(dir,"visibility-renderers.csv")))
                {
                    cost.WriteLine("frame,mode,baked,pair,eye,ticks,cycles,prepare,ns,vertices");
                    pixels.WriteLine("mode,frame,eye,total,exact,above4,above16,max,mean");
                    visits.WriteLine("frame,eye,mode,id,layer,inside,type,batch,radius");
                    proof.cost=cost;proof.pixels=pixels;proof.visits=visits;
                    if(variant==null)proof.Compare(views);
                    else proof.Screen(views,dir,variant);
                }
                Evidence.Write("visibility control complete batch={0} views={1}",batch,views.Length);
            }
            finally
            {
                VisibilityVisit.owner=null;
                foreach(VisibilityVisit p in proof.probes)Obj.Destroy(p);
                foreach(VisibilityClock clock in proof.clocks.Values)Obj.Destroy(clock);
                right.targetTexture=null;Obj.Destroy(owner);
            }
        }
    }
}
