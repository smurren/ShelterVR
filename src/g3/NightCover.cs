using System;
using System.Collections.Generic;
using UnityEngine;
using Obj = UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Only Night runs occlusion. Every accepted patch must separate the whole stereo eye
    // volume from the whole target. An uncertain edge always leaves it drawn.
    internal sealed class NightCover
    {
        sealed class Face
        {
            internal Vector3 a,b,c,n;
            internal Face ab,bc,ca;
            internal int tag;
        }
        sealed class Target
        {
            internal Vector3 center;
            internal float radius;
            internal Renderer mesh;
            internal Cluster cluster;
            internal Light light;
            internal bool hidden,pixel,vertex,dark,adjusted,grass;
            internal bool trunk;
            internal float weight,level;
            internal void Hide(bool value)
            {
                if(value == hidden)return;
                if(cluster!=null){
                    cluster.visible+=value?-1:1;
                    if(cluster.visible==(value?0:1) && cluster.group)cluster.group.enabled=!value;
                }else if(mesh)mesh.enabled=!value;
                if(light)light.enabled=!value && !dark;
                hidden=value;
            }
        }
        sealed class Branch
        {
            internal Vector3 lo,hi;
            internal int first,end;
            internal Branch left,right;
        }
        readonly List<Face> faces = new List<Face>();
        readonly List<Target> targets = new List<Target>();
        // Match the actual positions including UV seams. Open, duplicate
        // or unsupported edges must not become bridges through empty space.
        static long Edge(int a,int b){return ((long)a<<32)|(uint)b;}
        static Face Opposite(Dictionary<long,Face> edges,int a,int b)
        {
            Face f;
            return edges.TryGetValue(Edge(b,a),out f)?f:null;
        }
        void Add(MeshFilter filter)
        {
            Mesh mesh=filter.sharedMesh;
            if(!mesh || mesh.subMeshCount!=1)return;
            Vector3[] p=mesh.vertices;
            int[] v=mesh.GetTriangles(0);
            Matrix4x4 m=filter.transform.localToWorldMatrix;
            if(Vector3.Dot(Vector3.Cross(m.MultiplyVector(Vector3.right),
                m.MultiplyVector(Vector3.up)),m.MultiplyVector(Vector3.forward))<=0)return;
            var unique=new Dictionary<Vector3,int>();
            for(int i=0;i<p.Length;i++){
                p[i]=m.MultiplyPoint3x4(p[i]);
                if(!unique.ContainsKey(p[i]))unique.Add(p[i],i);
            }
            for(int i=0;i<v.Length;i++)v[i]=unique[p[v[i]]];
            var edges=new Dictionary<long,Face>();
            int start=faces.Count;
            for(int i=0;i<v.Length;i+=3){
                Face f=new Face();
                f.a=p[v[i]];f.b=p[v[i+1]];f.c=p[v[i+2]];
                f.n=Vector3.Cross(f.b-f.a,f.c-f.a).normalized;
                faces.Add(f);
                for(int j=0;j<3;j++){
                    long k=Edge(v[i+j],v[i+(j+1)%3]);
                    edges[k]=edges.ContainsKey(k)?null:f;
                }
            }
            for(int i=0;i<v.Length;i+=3){
                Face f=faces[start+i/3];
                f.ab=Opposite(edges,v[i],v[i+1]);
                f.bc=Opposite(edges,v[i+1],v[i+2]);
                f.ca=Opposite(edges,v[i+2],v[i]);
            }
        }

        Branch Split(int first,int end)
        {
            Branch b=new Branch();
            Vector3 lo=faces[first].a,hi=lo;
            for(int i=first;i<end;i++){
                Face f=faces[i];
                lo=Vector3.Min(lo,Vector3.Min(f.a,Vector3.Min(f.b,f.c)));
                hi=Vector3.Max(hi,Vector3.Max(f.a,Vector3.Max(f.b,f.c)));
            }
            b.lo=lo;b.hi=hi;
            if(end-first<=8){b.first=first;b.end=end;return b;}
            bool x=hi.x-lo.x>hi.z-lo.z;
            float mid=x?(hi.x+lo.x)*.5f:(hi.z+lo.z)*.5f;
            int split=first;
            for(int i=first;i<end;i++){
                Face f=faces[i];
                if((x?f.a.x:f.a.z)<mid){
                    faces[i]=faces[split];faces[split++]=f;
                }
            }
            if(split-first<(end-first)/8 || end-split<(end-first)/8)split=(end+first)/2;
            b.left=Split(first,split);b.right=Split(split,end);
            return b;
        }

        // The isolated import shim and the live plug-in compile the same
        // pure CPU implementation. The guard never maps the live plug-in.
        delegate int Query(float[] triangles,int[] neighbours,int count,float[] tree,int nodes,
            float[] balls,int[] hits,int size,int first,int step,float x,float y,float z);
        Query query;
        [System.Runtime.InteropServices.DllImport("ShelterVRG3", EntryPoint="NightOcclusion", CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]
        static extern int NativeOcclusion(float[] triangles,int[] neighbours,int count,float[] tree,int nodes,
            float[] balls,[System.Runtime.InteropServices.In,System.Runtime.InteropServices.Out] int[] hits,int size,int first,int step,float x,float y,float z);

        [System.Runtime.InteropServices.DllImport("sv.dll", EntryPoint="NightOcclusion", CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]
        static extern int OfflineOcclusion(float[] triangles,int[] neighbours,int count,float[] tree,int nodes,
            float[] balls,[System.Runtime.InteropServices.In,System.Runtime.InteropServices.Out] int[] hits,int size,int first,int step,float x,float y,float z);

        float[] triangles,tree,balls;
        int[] neighbours,hits;
        static void Put(float[] data,int i,Vector3 v)
        {
            data[i]=v.x;data[i+1]=v.y;data[i+2]=v.z;
        }
        int Flatten(Branch branch,int i)
        {
            int k=9*i;
            Put(tree,k,branch.lo);Put(tree,k+3,branch.hi);
            tree[k+6]=branch.first;tree[k+7]=branch.end;
            ++i;
            if(branch.left!=null)i=Flatten(branch.right,Flatten(branch.left,i));
            tree[k+8]=i;
            return i;
        }
        void Pack()
        {
            int n=faces.Count;
            tree=new float[18*n];
            int nodes=Flatten(Split(0,n),0);
            Array.Resize(ref tree,9*nodes);
            triangles=new float[12*n];neighbours=new int[3*n];
            for(int i=0;i<n;i++)faces[i].tag=i;
            for(int i=0;i<n;i++){
                Face f=faces[i];
                Put(triangles,12*i,f.a);Put(triangles,12*i+3,f.b);
                Put(triangles,12*i+6,f.c);Put(triangles,12*i+9,f.n);
                neighbours[i*3]=f.ab!=null?f.ab.tag:-1;
                neighbours[i*3+1]=f.bc!=null?f.bc.tag:-1;
                neighbours[i*3+2]=f.ca!=null?f.ca.tag:-1;
            }
            faces.Clear();
            hits=new int[targets.Count];balls=new float[4*targets.Count];
            for(int i=0;i<hits.Length;i++){
                hits[i]=-1;
                Put(balls,4*i,targets[i].center);
                balls[4*i+3]=targets[i].radius;
            }
        }
        ForestCards cards;
        internal static bool Stationary(Transform t, bool billboard)
        {
            Transform item=t;
            for(;t;t=t.parent){
                if(t.GetComponent(typeof(Animation))||t.GetComponent(typeof(Rigidbody)))return false;
                foreach(Component c in t.GetComponents(typeof(MonoBehaviour))){
                    if(!c)return false;
                    string k=c.GetType().Name;
                    if(k=="GroundTheme" || k=="Vegetation")continue;
                    if(!billboard || k!="Billboard" || t!=item)return false;
                }
            }
            return true;
        }
        // Some static burned trunks share a parent with animated branches.
        // Reject any trunk below a joint, even if it hasn't moved yet.
        static bool RigidTrunk(MeshRenderer r,Material m){
            if(r.gameObject.layer!=0 || m.name!="BurnedPineTree" || !r.name.StartsWith("burnedtree"))return false;
            Transform t=r.transform;
            if(t.parent && t.parent.name==t.name)t=t.parent;
            if(!t.parent || (t.parent.name!="trees" && t.parent.name!="Trees_DONTMOVE") || !t.parent.parent || t.parent.parent.name!="01_Geometry")return false;
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            for(t=r.transform;t;t=t.parent){
                if(t.rigidbody || t.animation)return false;
                foreach(Component component in t.GetComponents(typeof(MonoBehaviour))){
                    if(!component || component.GetType().Name!="WindAffected")return false;
                    var field=component.GetType().GetField("_joints",flags);
                    if(field==null)return false;
                    foreach(object joint in (Array)field.GetValue(component)){
                        var root=joint.GetType().GetField("_transform0",flags);
                        if(root==null)return false;
                        Transform bone=root.GetValue(joint) as Transform;
                        if(!bone || bone==r.transform || r.transform.IsChildOf(bone))return false;
                    }
                }
            }
            return true;
        }
        internal static NightCover Begin(Camera camera,bool offline)
        {
            bool valley=Application.loadedLevelName=="05_Forest" && Environment.GetEnvironmentVariable("SHELTERVR_FINAL_FOREST")!="0";
            bool river=Application.loadedLevelName=="03_Water" &&
                Environment.GetEnvironmentVariable("SHELTERVR_RIVER_SCENE")!="0";
            bool burn=Application.loadedLevelName=="02_Fire_01" && FireSurface.Surface &&
                Environment.GetEnvironmentVariable("SHELTERVR_FIRE_FRONT")!="0";
            // Nurture shares compatible tree skins and stationary material groups.
            // Only the matching firefly lights share the distance fade.
            bool nurture=Application.loadedLevelName=="Nurture";
            bool opening=Application.loadedLevelName=="01_Forest";
            bool reuse=river || valley || burn || nurture || opening;
            if(!reuse && (Application.loadedLevelName!="04_Night" ||
               Environment.GetEnvironmentVariable("SHELTERVR_NIGHT_COVER")=="0"))return null;
            try{
                if(camera.nearClipPlane>.1f || camera.farClipPlane<(burn?299:800) ||
                   (camera.cullingMask & (1<<10))==0 || camera.layerCullDistances[10]!=0)
                    throw new InvalidOperationException("Unsupported terrain camera");
                float[] ranges=camera.layerCullDistances;
                bool extend=ranges[11]==60 && ranges[12]==100 && ranges[0]==0 && !camera.layerCullSpherical &&
                    (camera.cullingMask & 1)!=0 && Environment.GetEnvironmentVariable("SHELTERVR_MEADOW")!="0";
                NightCover cover=Create(reuse,valley,extend);
                if(burn){
                    try{FireSurface.Join();}
                    catch(Exception ex){FireSurface.Stop();Evidence.Write("Fire field fallback {0}",ex.Message);}
                }
                if(!reuse && cover!=null)cover.query=offline?new Query(OfflineOcclusion):new Query(NativeOcclusion);
                if(cover!=null && (reuse || cover.vertexTrial && Environment.GetEnvironmentVariable("SHELTERVR_NIGHT_TREES")!="0")){
                    try{cover.trees=true;cover.GroupTrees(camera);}
                    catch(Exception e){
                        foreach(Cell cell in cover.cells)cell.Dispose();
                        cover.cells.Clear();cover.trees=false;
                        Evidence.Write("Night trees inactive {0}",e.Message);
                    }
                }
                if(cover!=null && (reuse || cover.vertexTrial && Environment.GetEnvironmentVariable("SHELTERVR_NIGHT_SCENERY")!="0")){
                    try{cover.GroupScenery();}
                    catch(Exception e){
                        cover.DisposeScenery();
                        Evidence.Write("Night scenery inactive {0}",e.Message);
                    }
                }
                if(cover!=null && Environment.GetEnvironmentVariable("SHELTERVR_RIVER_FOAM")!="0"){
                    try{cover.GroupFoam();}
                    catch(Exception ex){cover.SetFoam(true);Evidence.Write("River foam fallback {0}",ex);}
                }
                if(cover!=null && (valley || cover.meadow)){
                    cover.cards=new ForestCards();
                    try{
                        cover.cards.Build(camera.transform.position,valley);
                        if(!cover.cards.Active)cover.cards=null;
                    }
                    catch(Exception ex){
                        cover.cards.Restore();cover.cards=null;
                        Evidence.Write("Valley cards inactive {0}",ex);
                    }
                }
                return cover;
            }catch(Exception error){
                Evidence.Write("Night cover inactive {0}",error.Message);
                return null;
            }
        }

        static NightCover Create(bool reuse,bool valley,bool extend)
        {
            NightCover map=new NightCover{closing=valley,geometryOnly=reuse,nursery=Application.loadedLevelName=="Nurture"};
            bool opening=Application.loadedLevelName=="01_Forest";
            bool hillside=map.hillside=map.nursery || (opening && Environment.GetEnvironmentVariable("SHELTERVR_HILLSIDE")!="0");
            map.meadow=reuse && extend;
            foreach(MeshRenderer r in Obj.FindObjectsOfType(typeof(MeshRenderer))){
                if(!r.enabled || !r.sharedMaterial)continue;
                Transform t=r.transform;
                while(t.parent && t.parent.parent)t=t.parent;
                if(!t.parent)continue;
                string root=t.parent.name;
                bool vista=valley && root=="Johannes Vista" && t.name=="Bone01 Static Copy(Clone)" && r.name=="MeshClone";
                if(root!="01_Geometry" && !ForestCards.Foliage(root) && !vista)continue;
                Material mat=r.sharedMaterial;
                string shader=mat.shader.name;

                // Retain the authored transforms for close roots and wind-driven
                // undergrowth at the valley exit. Plant cards have their own path.
                if(valley && (t.name=="Roots" || shader=="Diffuse Simple Cutout" ||
                    mat.name=="Bush01" || mat.name=="undergrowth01"))continue;
                if(!reuse && mat.name=="Earth01" && shader=="Custom/DiffuseSimpleLightingShaded" &&
                   t.name.ToLowerInvariant()=="ground" && r.gameObject.layer==10 && Stationary(r.transform,false) && r.sharedMaterials.Length==1 && mat.renderQueue<=2500){
                    MeshFilter f=r.GetComponent(typeof(MeshFilter)) as MeshFilter;
                    if(f)map.Add(f);
                    continue;
                }
                // Decorative LeafGround patches changed pixels on a restored-camera
                // comparison at the first scare. Keep the entire material drawn.
                if(mat.name=="LeafGround01" || reuse && t.name=="_GROUND")continue;
                bool brush=shader=="Wind/Diffuse" && t.name=="trees_brush" &&
                    (mat.name=="OakLeafs01" || mat.name=="OakLeafs06") && r.sharedMaterials.Length==1;
                bool extra=FireSurface.Surface && ((mat.name=="BurnedGrass" && r.gameObject.layer==10 &&
                    shader=="Diffuse" && r.name.StartsWith("cliff")) ||
                    (mat.name=="Burnedundergrowth01Alpha" && shader=="Transparent/Cutout/Diffuse" && r.gameObject.layer==0));
                if(!brush && !extra && !(reuse && shader=="Wind/Diffuse") && shader!="Diffuse Simple Cutout" && shader!="Wind/Diffuse Alpha Cutout" &&
                   shader!="Custom/DiffuseSimpleLighting" && shader!="Custom/DiffuseSimpleLightingShaded")continue;
                Bounds b=r.bounds;
                // The 26-unit cutoff was a limit for Night's occlusion balls.
                // In the closing forest, merge compatible baked tree and grass
                // chunks as well. Keep the original material and mesh streams.
                // Only matching combined wind cutouts use the Meadow range.
                // Twigs are distinct from tree branches, roots and cover volumes.
                bool grass=map.meadow && ForestCards.Foliage(root) &&
                    (mat.name=="grassS01" || mat.name=="foliage01" || hillside && mat.name=="branchesS01" && t.name=="Branches") &&
                    r.gameObject.layer==11 && shader=="Wind/Diffuse Alpha Cutout" && r.name.StartsWith("Combined ") &&
                    r.sharedMaterials.Length==1 && r.transform.lossyScale==Vector3.one;
                if(opening && !hillside && !grass)continue;
                // Keep early batches and independent rotating cards under one owner.
                if(hillside && (r.isPartOfStaticBatch || shader=="Diffuse Simple Cutout" && r.GetComponent("Billboard")))continue;
                bool combined=(hillside && t.name=="Trees_Brush") || (valley && (t.name=="trees" || t.name=="Grass"));
                bool large=hillside && (mat.name=="Rock01" || mat.name=="undergrowth01" || mat.name=="Grass01" ||
                    mat.name=="GrassHigh01" || mat.name=="CaveRock" || mat.name=="CavePinetree");
                bool chunks=grass || large || combined && r.gameObject.layer==0 &&
                    r.name.StartsWith("Combined ") && r.transform.lossyScale==Vector3.one;
                bool backdrop=FireSurface.Surface && mat.name=="BurnedPineTree" && root=="09_Foilage" &&
                    t.name=="burnedreesBackground01" && r.gameObject.layer==0 && r.name.StartsWith("Combined ") &&
                    r.transform.lossyScale==Vector3.one;
                bool branch=FireSurface.Surface && (RigidTrunk(r,mat) ||
                    (backdrop || extra || mat.name=="BurnedPineTree" && r.name.StartsWith("burnedstump")) &&
                    Stationary(r.transform,false));
                if(!branch && (mat.name=="Earth01" || (!chunks && b.extents.magnitude>26) || !Stationary(r.transform,shader=="Diffuse Simple Cutout")))continue;
                Vector3 center=shader=="Diffuse Simple Cutout" ? r.transform.position : b.center;
                map.targets.Add(new Target{mesh=r,center=center,grass=grass,trunk=branch,
                    radius=Vector3.Distance(center,b.center)+b.extents.magnitude+(brush?4f:shader=="Wind/Diffuse Alpha Cutout"?2f:.4f)});
            }
            map.firstLight=map.targets.Count;
            map.vertexTrial=!reuse && Environment.GetEnvironmentVariable("SHELTERVR_NIGHT_VERTEX")!="0";
            if(!reuse || map.nursery)foreach(Light l in Obj.FindObjectsOfType(typeof(Light))){
                Transform parent=l.transform.parent;
                if(l.enabled && l.type==LightType.Point && l.shadows==LightShadows.None &&
                   l.name=="light" && parent && parent.name=="fireflies01"){
                    map.targets.Add(new Target{light=l,center=l.transform.position,radius=l.range+.4f,
                        pixel=l.renderMode==LightRenderMode.ForcePixel});
                }
            }
            Evidence.Write("night coverage faces={0} targets={1} lamps={2} vertexTrial={3}",map.faces.Count,
                map.targets.Count,map.targets.Count-map.firstLight,map.vertexTrial);
            // No certified terrain occluder outside Night. Nurture can still
            // attenuate its fireflies without submitting a visibility job.
            if(reuse){
                map.rangeTrial=map.nursery && map.targets.Count>map.firstLight;
                return map;
            }
            if(map.faces.Count==0 || map.targets.Count==0)return null;
            map.rangeTrial=map.vertexTrial && Environment.GetEnvironmentVariable("SHELTERVR_NIGHT_RANGE")!="0";
            map.Pack();
            Evidence.Write("Night range={0}",map.rangeTrial);
            return map;
        }

        // The worker owns only immutable scene arrays and a scratch result.
        // Set publishes a single job. The volatile completion releases its
        // result to the main thread. Never wait for it to draw either eye.
        System.Threading.AutoResetEvent wake;
        System.Threading.Thread thread;
        volatile bool stopping,busy,failed;
        int[] pending;
        Vector3 requested,checkedAt;
        bool valid,submitted;
        int applied,expired,firstLight,hiddenMeshes,hiddenLights,vertexLights;
        internal bool vertexTrial;
        void Work()
        {
            try{
                for(;;){
                    wake.WaitOne();
                    if(stopping)return;
                    Vector3 p=requested;
                    long start=Timeline.Now();
                    if(query(triangles,neighbours,triangles.Length/12,tree,tree.Length/9,
                        balls,pending,pending.Length,0,1,p.x,p.y,p.z)!=1){
                        failed=true;
                        return;
                    }
                    duration=Timeline.Now()-start;
                    busy=false;
                }
            }catch(Exception){failed=true;}
        }

        // A separate, explicit lighting comparison. Leave the emitter,
        // falloff, animation, family light and close receivers alone.
        void Lights(Vector3 here)
        {
            int count=0;
            for(int i=firstLight;i<targets.Count;i++){
                Target t=targets[i];
                if(!t.pixel)continue;
                float limit=t.vertex?290:310;
                // Even a fully buried vertex light can change Unity's light
                // selection. Keep occluded lights in their original mode.
                bool useVertex=!t.hidden && (t.center-here).sqrMagnitude>limit*limit;
                if(useVertex)count++;
                if(useVertex==t.vertex || !t.light)continue;
                t.light.renderMode=useVertex?LightRenderMode.ForceVertex:LightRenderMode.ForcePixel;
                t.vertex=useVertex;
            }
            vertexLights=count;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool QueryPerformanceFrequency(out long value);

        // WindAffected changes joints within 100 horizontal units of the
        // gameplay camera. Beyond that boundary, retain the last actual bend,
        // including the pose of a tree the family has already passed.
        sealed class Bend {
            internal Transform[] joints;
            internal Matrix4x4[] bind;
            internal BoneWeight[] weights;
            internal Vector3[] vertices,normals;
            readonly Matrix4x4[] skin=new Matrix4x4[3];
            internal void Sample(){
                for(int i=0;i<joints.Length;i++)skin[i]=joints[i].localToWorldMatrix*bind[i];
            }
            internal void Apply(int i,out Vector3 p,out Vector3 n){
                BoneWeight b=weights[i];
                Vector3 v=vertices[i],normal=normals[i];
                Matrix4x4 a=skin[b.boneIndex0];
                p=a.MultiplyPoint3x4(v)*b.weight0;
                n=a.MultiplyVector(normal)*b.weight0;
                if(b.weight1!=0){
                    a=skin[b.boneIndex1];
                    p+=a.MultiplyPoint3x4(v)*b.weight1;n+=a.MultiplyVector(normal)*b.weight1;
                }
                if(b.weight2!=0){
                    a=skin[b.boneIndex2];
                    p+=a.MultiplyPoint3x4(v)*b.weight2;n+=a.MultiplyVector(normal)*b.weight2;
                }
                n.Normalize();
            }
        }

        // Existing rest-only cells retire permanently. Hillside cells can
        // sample a stationary pose again once all their sources leave range.
        sealed class Cell {
            internal readonly List<SkinnedMeshRenderer> originals=new List<SkinnedMeshRenderer>();
            internal readonly List<Vector3> pivots=new List<Vector3>();
            internal readonly List<MeshRenderer> batches=new List<MeshRenderer>();
            internal readonly List<Mesh> geometry=new List<Mesh>();
            internal readonly Dictionary<Material,Part> parts=new Dictionary<Material,Part>();
            internal bool active;
            internal List<Bend> bends;
            internal void Refresh(){
                foreach(Bend bend in bends)bend.Sample();
                foreach(Part p in parts.Values)p.Refresh();
            }
            internal void Use(bool combined){
                foreach(SkinnedMeshRenderer r in originals)if(r)r.enabled=!combined;
                foreach(MeshRenderer r in batches)if(r)r.enabled=combined;
            }
            internal bool Close(Vector3 camera,float limit){
                foreach(Vector3 pivot in pivots){
                    Vector3 delta=camera-pivot;
                    if(delta.x*delta.x+delta.z*delta.z<limit)return true;
                }
                return false;
            }
            internal void Dispose(){
                if(active)Use(false);
                foreach(MeshRenderer r in batches)if(r)Obj.Destroy(r.gameObject);
                foreach(Mesh m in geometry)if(m)Obj.Destroy(m);
            }
        }
        sealed class Part {
            internal List<Vector3> points=new List<Vector3>(),normals=new List<Vector3>();
            internal List<Vector2> uv=new List<Vector2>();
            internal List<Color32> colors=new List<Color32>();
            internal List<int> indices=new List<int>();
            readonly List<int> ids=new List<int>();
            readonly List<Bend> sources=new List<Bend>();
            internal Mesh live;
            Vector3[] bent,up;
            internal void Refresh(){
                if(bent==null){
                    bent=new Vector3[ids.Count];up=new Vector3[ids.Count];
                    // Release construction lists after upload. Only positions
                    // and normals can change on a later return to distance.
                    points=normals=null;uv=null;colors=null;indices=null;
                }
                for(int i=0;i<ids.Count;i++)sources[i].Apply(ids[i],out bent[i],out up[i]);
                live.vertices=bent;live.normals=up;live.RecalculateBounds();
            }
            internal void Append(Matrix4x4 basis,Vector3[] p,Vector3[] n,Vector2[] u,Color32[] c,int[] triangles,Bend bend){
                int[] lookup=new int[p.Length];
                foreach(int index in triangles){
                    if(lookup[index]==0){
                        if(bend!=null){ids.Add(index);sources.Add(bend);}
                        points.Add(basis.MultiplyPoint3x4(p[index]));
                        normals.Add(basis.MultiplyVector(n[index]).normalized);
                        uv.Add(u[index]);
                        colors.Add(c[index]);
                        lookup[index]=points.Count;
                    }
                    indices.Add(lookup[index]-1);
                }
            }
        }
        readonly List<Cell> cells=new List<Cell>();
        Camera stock;
        int treeCount,retired;
        bool geometryOnly,closing,nursery,meadow,hillside;
        internal bool trees;
        internal bool HasPlants {get{return cards!=null || windPatches.Count!=0;}}
        internal bool GeometryTrial {get{return trees || scenery.Count>0 || cards!=null || compactFoam;}}
        // Keep the per-source visibility certificates. A cell may turn off
        // only when all its sources are occluded.
        sealed class Cluster {
            internal readonly List<Target> sources=new List<Target>();
            internal MeshRenderer group;
            internal Mesh mesh;
            internal int visible,vertices;
            internal Bounds bounds;
            internal void Select(bool use){
                foreach(Target t in sources)if(t.mesh)t.mesh.enabled=!use && !t.hidden;
                if(group)group.enabled=use && visible>0;
            }
        }
        readonly List<Cluster> scenery=new List<Cluster>();
        readonly List<ParticleSystemRenderer> emitters=new List<ParticleSystemRenderer>();
        readonly List<MeshFilter> surfaces=new List<MeshFilter>();
        Mesh originalFoam,compactFoam;
        // One vertex per position, first corner wins. Topology and animated
        // transforms are unchanged. The changed facet shading was accepted on River.
        void GroupFoam(){
            foreach(ParticleSystemRenderer r in Obj.FindObjectsOfType(typeof(ParticleSystemRenderer))){
                Transform parent=r.transform.parent;
                if(!r.enabled || !parent || (parent.name!="10_Effects" && parent.name!="08_Effects") ||
                   (r.name!="foamString01" && r.name!="foamString02" && r.name!="foamString03" && r.name!="foamString04") ||
                   !r.sharedMaterial || r.sharedMaterial.name!="Foam01" ||
                   r.sharedMaterial.shader.name!="Custom/DiffuseSimpleLighting" || !r.mesh || r.mesh.vertexCount!=197)continue;
                if(!originalFoam)originalFoam=r.mesh;
                if(r.mesh==originalFoam)emitters.Add(r);
            }
            if(!originalFoam || originalFoam.subMeshCount!=1)return;
            Mesh src=originalFoam;
            var lookup=new Dictionary<Vector3,int>();
            var p=src.vertices;var u=src.uv;var n=src.normals;var c=src.colors32;var t=src.tangents;
            Evidence.Write("River foam streams p={0} uv={1} n={2} c={3} t={4}",p.Length,u.Length,n.Length,c.Length,t.Length);
            if(u.Length!=197 || n.Length!=197 || c.Length!=197 || t.Length!=197)return;
            int[] ix=src.triangles;
            var pos=(Vector3[])p.Clone();var uv=(Vector2[])u.Clone();var normals=(Vector3[])n.Clone();var colors=(Color32[])c.Clone();var tangents=(Vector4[])t.Clone();
            int seams=0,shades=0;
            for(int i=0;i<ix.Length;i++){
                int v=ix[i],j;
                if(!lookup.TryGetValue(pos[v],out j)){
                    j=lookup.Count;
                    lookup.Add(pos[v],j);
                    p[j]=pos[v];u[j]=uv[v];n[j]=normals[v];c[j]=colors[v];t[j]=tangents[v];
                }else{
                    if(u[j]!=uv[v] || !c[j].Equals(colors[v]))seams++;
                    if(n[j]!=normals[v])shades++;
                }
                ix[i]=j;
            }
            int size=lookup.Count;
            Evidence.Write("River foam n={0} size={1} seams={2} shades={3}",emitters.Count,size,seams,shades);
            if(size!=39 || ix.Length!=222 || seams!=34 || shades!=176)return;
            Array.Resize(ref p,size);Array.Resize(ref u,size);Array.Resize(ref n,size);Array.Resize(ref c,size);Array.Resize(ref t,size);
            compactFoam=new Mesh();
            compactFoam.vertices=p;compactFoam.normals=n;compactFoam.uv=u;compactFoam.colors32=c;compactFoam.tangents=t;
            compactFoam.triangles=ix;compactFoam.bounds=src.bounds;
            foreach(MeshFilter f in Obj.FindObjectsOfType(typeof(MeshFilter))){
                if(f.name!="foam01" || f.sharedMesh!=originalFoam)continue;
                MeshRenderer r=f.GetComponent(typeof(MeshRenderer)) as MeshRenderer;
                if(!r || r.isPartOfStaticBatch || !r.sharedMaterial || r.sharedMaterial.name!="Foam01" ||
                   r.sharedMaterial.shader.name!="Custom/DiffuseSimpleLighting")continue;
                surfaces.Add(f);
            }
            Evidence.Write("River foam surfaces={0}",surfaces.Count);
            SetFoam(false);
        }
        void SetFoam(bool original){
            if(!compactFoam)return;
            Mesh m=original?originalFoam:compactFoam;
            foreach(ParticleSystemRenderer r in emitters)if(r)r.mesh=m;
            foreach(MeshFilter f in surfaces)if(f)f.sharedMesh=m;
        }
        void GroupScenery(){
            Dictionary<Mesh,bool> readable=new Dictionary<Mesh,bool>();
            Dictionary<string,Cluster> groups=new Dictionary<string,Cluster>();
            for(int i=0;i<firstLight;i++){
                Target t=targets[i];
                Renderer r=t.mesh;
                if(!r || !r.enabled || r.isPartOfStaticBatch || r.useLightProbes || r.lightmapIndex>=0 ||
                   (!t.grass && r.gameObject.layer!=10 && r.gameObject.layer!=0) || !t.trunk && !Stationary(r.transform,false))continue;
                MeshFilter filter=r.GetComponent(typeof(MeshFilter)) as MeshFilter;
                if(!filter || !filter.sharedMesh || !ForestBatch.Readable(filter.sharedMesh,readable))continue;
                Mesh m=filter.sharedMesh;
                bool wind;
                if(r.sharedMaterials.Length!=m.subMeshCount)continue;
                if(!ForestBatch.Materials(r,out wind)){
                    if(!t.trunk)continue;
                    bool safe=true;
                    foreach(Material mat in r.sharedMaterials){
                        if(!mat || !mat.shader || mat.renderQueue>2500){safe=false;break;}
                        string shader=mat.shader.name;
                        if(shader!="Custom/DiffuseSimpleLighting" && shader!="Custom/DiffuseSimpleLightingShaded" &&
                           shader!="Diffuse" && shader!="Transparent/Cutout/Diffuse")safe=false;
                    }
                    if(!safe)continue;
                }
                // Measure the broader static treatment separately from the rigid forest policy.
                Vector3 p=t.center;
                float span=t.trunk?106:t.grass?64:FireSurface.Surface?155:hillside && !nursery?160:geometryOnly?240:84;
                string key=r.gameObject.layer+":"+Mathf.FloorToInt(p.x/span)+":"+Mathf.FloorToInt(p.z/span);
                if(t.trunk)key+=":burn";
                bool eligible=true;
                foreach(Material mat in r.sharedMaterials){
                    if(mat.name.StartsWith("undergrowth") || mat.name=="Moss01" ||
                       (mat.HasProperty("_ShadowAngle") && mat.GetFloat("_ShadowAngle")<=.0001f))eligible=false;
                    key+=":"+mat.GetInstanceID();
                }
                if(!eligible && !geometryOnly)continue;
                Cluster group;
                if(geometryOnly){
                    key+=":"+r.castShadows+":"+r.receiveShadows;
                    while(groups.TryGetValue(key,out group) && group.vertices+m.vertexCount*m.subMeshCount>60000)key+="+";
                }
                if(!groups.TryGetValue(key,out group))groups[key]=group=new Cluster();
                group.vertices+=m.vertexCount*m.subMeshCount;
                group.sources.Add(t);
            }
            int count=0;
            foreach(Cluster group in groups.Values){
                if(group.sources.Count<2 && !group.sources[0].grass)continue;
                Renderer r=group.sources[0].mesh;
                var inputs=new List<CombineInstance>();
                int vertices=0;
                bool compatible=true;
                foreach(Target t in group.sources){
                    Mesh m=((MeshFilter)t.mesh.GetComponent(typeof(MeshFilter))).sharedMesh;
                    if(t.mesh.castShadows!=r.castShadows || t.mesh.receiveShadows!=r.receiveShadows)compatible=false;
                    vertices+=m.vertexCount*m.subMeshCount;
                    inputs.Add(new CombineInstance{mesh=m,transform=t.mesh.localToWorldMatrix});
                }
                if(!compatible || vertices>60000)continue;
                scenery.Add(group);
                Mesh mesh=new Mesh();
                group.mesh=mesh;
                Material[] materials=r.sharedMaterials;
                if(materials.Length==1)mesh.CombineMeshes(inputs.ToArray(),true,true);
                else{
                    List<Mesh> parts=new List<Mesh>();
                    List<CombineInstance> combined=new List<CombineInstance>();
                    try{
                        for(int j=0;j<materials.Length;j++){
                            Mesh part=new Mesh();parts.Add(part);
                            var sub=inputs.ToArray();
                            for(int k=0;k<sub.Length;k++)sub[k].subMeshIndex=j;
                            part.CombineMeshes(sub,true,true);
                            combined.Add(new CombineInstance{mesh=part});
                        }
                        mesh.CombineMeshes(combined.ToArray(),false,false);
                    }finally{foreach(Mesh part in parts)Obj.Destroy(part);}
                }
                if(mesh.vertexCount==0 || mesh.subMeshCount!=materials.Length)
                    throw new InvalidOperationException("Night cluster mesh");
                for(int j=0;j<materials.Length;j++){
                    int expected=0;
                    foreach(CombineInstance input in inputs)expected+=input.mesh.GetTriangles(j).Length;
                    if(mesh.GetTriangles(j).Length!=expected)throw new InvalidOperationException("Night cluster indices");
                }
                mesh.RecalculateBounds();
                var g=new GameObject("Night static");
                g.layer=group.sources[0].grass?0:r.gameObject.layer;
                group.group=(MeshRenderer)g.AddComponent(typeof(MeshRenderer));
                group.group.enabled=false;
                ((MeshFilter)g.AddComponent(typeof(MeshFilter))).sharedMesh=mesh;
                group.group.sharedMaterials=materials;
                group.group.castShadows=r.castShadows;
                group.group.receiveShadows=r.receiveShadows;
                group.visible=group.sources.Count;
                count+=group.visible;
            }
            int grasses=0;
            foreach(Cluster group in scenery){
                foreach(Target t in group.sources)t.cluster=group;
                group.Select(true);
                if(!group.sources[0].grass)continue;
                windPatches.Add(group);
                grasses+=group.sources.Count;
                group.bounds=group.group.bounds;
            }
            if(windPatches.Count!=0)Evidence.Write("Meadow wind sources={0} groups={1}",grasses,windPatches.Count);
            Evidence.Write("Night scenery meshes={0} groups={1}",count,scenery.Count);
        }
        readonly List<Cluster> windPatches=new List<Cluster>();
        // Use the nearest point of the whole cell. A head turn cannot cross
        // the original camera-depth limit while a patch is in either eye.
        void WindRange(Vector3 anchor){
            foreach(Cluster block in windPatches){
                bool active=block.bounds.SqrDistance(anchor)<=200*200;
                if((block.visible!=0)==active)continue;
                block.visible=active?block.sources.Count:0;
                block.group.enabled=active;
            }
        }
        void DisposeScenery(){
            windPatches.Clear();
            foreach(Cluster g in scenery){
                g.Select(false);
                foreach(Target t in g.sources)t.cluster=null;
                if(g.group)Obj.Destroy(g.group.gameObject);
                if(g.mesh)Obj.Destroy(g.mesh);
            }
            scenery.Clear();
        }
        void GroupTrees(Camera camera){
            stock=camera;
            bool openingTrees=nursery || Application.loadedLevelName=="01_Forest";
            var tiles=new Dictionary<int,Cell>();
            foreach(SkinnedMeshRenderer r in Obj.FindObjectsOfType(typeof(SkinnedMeshRenderer))){
                if(!r.enabled || r.gameObject.layer!=0)continue;
                Transform root=r.transform;
                while(root.parent && root.parent.parent && root.parent.parent.parent)root=root.parent;
                if(!root.parent || !root.parent.parent)continue;
                bool reed=hillside && root.parent.name=="Reed";
                if(openingTrees){
                    if((!reed && root.parent.name!="Trees") || root.parent.parent.name!="01_Geometry")continue;
                }else if(root.parent.name!="trees" || (root.parent.parent.name!="09_Foilage" && root.parent.parent.name!="01_Geometry"))continue;
                Vector3 pivot=root.position,delta=pivot-camera.transform.position;
                if(!hillside && delta.x*delta.x+delta.z*delta.z<115*115)continue;
                Transform[] joints=r.bones;
                Mesh m=r.sharedMesh;
                if(!m || m.subMeshCount!=(reed?1:2) || joints.Length<2 || joints.Length>3)continue;
                Material[] mat=r.sharedMaterials;
                if(reed){
                    if(mat.Length!=1 || !mat[0] || mat[0].name!="reedS01" || mat[0].shader.name!="Diffuse Simple Cutout")continue;
                }else{
                    if(mat.Length!=2 || !mat[0] || !mat[1])continue;
                    int wind=mat[0].shader.name=="Wind/Diffuse"?0:1;
                    if(mat[wind].shader.name!="Wind/Diffuse" || mat[1-wind].shader.name!="Custom/DiffuseSimpleLightingShaded")continue;
                }
                Matrix4x4[] bind=m.bindposes;
                if(bind.Length!=joints.Length)continue;
                Matrix4x4 basis=joints[0].localToWorldMatrix*bind[0];
                bool rest=true;
                for(int j=1;j<joints.Length;j++){
                    Matrix4x4 other=joints[j].localToWorldMatrix*bind[j];
                    for(int v=0;v<16;v++)if(!(Mathf.Abs(basis[v]-other[v])<.001f))rest=false;
                }
                if(!rest && !hillside)continue;
                Vector3[] p=m.vertices,n=m.normals;
                Vector2[] u=m.uv;
                Color32[] c=m.colors32;
                if(p.Length==0 || n.Length!=p.Length || u.Length!=p.Length || c.Length!=p.Length)continue;
                // River's open valley has long sightlines. Keep the immediate
                // approach separate so whole far groups don't retire at spawn.
                int key=FireSurface.Surface?Mathf.FloorToInt(pivot.x/60)*4096+Mathf.FloorToInt(pivot.z/60):closing || openingTrees
                    ? Mathf.FloorToInt(pivot.x/72)*4096+Mathf.FloorToInt(pivot.z/72)
                    : geometryOnly
                    ? Mathf.FloorToInt((pivot.x+108)/216)*4096+Mathf.FloorToInt((pivot.z+108)/216)
                    : Mathf.FloorToInt(pivot.x/108)*4096+Mathf.FloorToInt(pivot.z/108);
                Bend bend=null;
                if(hillside){
                    if(!root.GetComponent("WindAffected") || !ForestBatch.ForestGeometry(r.transform,true))continue;
                    BoneWeight[] weights=m.boneWeights;
                    if(weights.Length!=p.Length)continue;
                    bool valid=true;
                    foreach(BoneWeight b in weights)
                        if(b.weight3!=0 || (uint)b.boneIndex0>=joints.Length ||
                           b.weight1!=0 && (uint)b.boneIndex1>=joints.Length ||
                           b.weight2!=0 && (uint)b.boneIndex2>=joints.Length ||
                           !(Mathf.Abs(1-b.weight0-b.weight1-b.weight2)<.001f))valid=false;
                    if(!valid)continue;
                    bend=new Bend{joints=joints,bind=bind,weights=weights,vertices=p,normals=n};
                    // Keep the riverbank and the hillside in separate cells.
                    key=Mathf.FloorToInt((pivot.x+16)/66)*4096+Mathf.FloorToInt((pivot.z+25)/66);
                    if(reed)key+=10000000;
                }
                Cell cell;
                if(!tiles.TryGetValue(key,out cell))tiles[key]=cell=new Cell();
                if(bend!=null){
                    if(cell.bends==null)cell.bends=new List<Bend>();
                    cell.bends.Add(bend);
                }
                cell.originals.Add(r);
                cell.pivots.Add(pivot);
                for(int j=0;j<mat.Length;j++){
                    Part part;
                    if(!cell.parts.TryGetValue(mat[j],out part))cell.parts[mat[j]]=part=new Part();
                    part.Append(basis,p,n,u,c,m.GetTriangles(j),bend);
                }
            }
            int groups=0;
            foreach(Cell cell in tiles.Values){
                if(!hillside && cell.originals.Count<2)continue;
                cells.Add(cell);
                foreach(KeyValuePair<Material,Part> entry in cell.parts){
                    Part p=entry.Value;
                    if(p.points.Count>65000)throw new InvalidOperationException("Night tree batch too large");
                    Mesh mesh=new Mesh();
                    cell.geometry.Add(mesh);
                    p.live=mesh;
                    mesh.vertices=p.points.ToArray();
                    mesh.normals=p.normals.ToArray();
                    mesh.uv=p.uv.ToArray();
                    mesh.colors32=p.colors.ToArray();
                    mesh.triangles=p.indices.ToArray();
                    mesh.RecalculateBounds();
                    GameObject g=new GameObject("Night distant trees");
                    MeshRenderer renderer=(MeshRenderer)g.AddComponent(typeof(MeshRenderer));
                    cell.batches.Add(renderer);
                    renderer.enabled=false;
                    ((MeshFilter)g.AddComponent(typeof(MeshFilter))).sharedMesh=mesh;
                    renderer.sharedMaterial=entry.Key;
                    groups++;
                }
                if(!hillside)cell.parts.Clear();
                else cell.Refresh();
                treeCount+=cell.originals.Count;
            }
            foreach(Cell cell in cells){cell.active=true;cell.Use(true);}
            Evidence.Write("Night trees skins={0} groups={1} cells={2}",treeCount,groups,cells.Count);
        }
        int refrozen;
        void RetireNear(){
            Vector3 p=stock.transform.position;
            // Restore approaching cells immediately. One rebuild per pair
            // at most, with hysteresis. Pending cells keep their stock skins.
            bool rebuilt=false;
            foreach(Cell cell in cells){
                if(!cell.active){
                    if(cell.bends!=null && !rebuilt && !cell.Close(p,112*112)){
                        cell.Refresh();
                        cell.active=true;
                        cell.Use(true);
                        retired-=cell.originals.Count;
                        refrozen+=cell.originals.Count;
                        rebuilt=true;
                    }
                    continue;
                }
                if(!cell.Close(p,cell.bends==null?108*108:103*103))continue;
                cell.Use(false);
                retired+=cell.originals.Count;
                cell.active=false;
            }
        }
        internal void ReferencePlants(bool extended){
            if(cards!=null)cards.ReferenceRange(extended);
            foreach(Cluster block in windPatches)if(block.visible!=0)
                foreach(Target t in block.sources)t.mesh.gameObject.layer=extended?0:11;
        }
        internal void ReferenceGeometry(bool original){
            FireSurface.Reference(original);SetFoam(original);
            if(cards!=null)cards.Original(original);
            foreach(Cluster g in scenery)g.Select(!original);
            foreach(Cell cell in cells)if(cell.active)cell.Use(!original);
        }
        // Optional attenuation, measured from the surface of each light's
        // influence volume. A common position and weight serve both eyes.
        internal bool rangeTrial;
        int darkLights,fading;
        void Range(Vector3 here){
            darkLights=fading=0;
            for(int i=firstLight;i<targets.Count;i++){
                Target t=targets[i];
                float distance=Vector3.Distance(t.center,here)-t.radius;
                float weight=1-Mathf.SmoothStep(0,1,(distance-44f)/26f);
                t.weight=weight;
                bool dark=weight<=0;
                if(!t.hidden){
                    if(dark)darkLights++;
                    else if(weight<1)fading++;
                }
                if(t.dark==dark)continue;
                t.dark=dark;
                if(!t.hidden && t.light)t.light.enabled=!dark;
            }
            Attenuate(true);
        }
        // Restore intensity before any gameplay or animation callback.
        internal void Attenuate(bool apply){
            for(int i=firstLight;i<targets.Count;i++){
                Target t=targets[i];
                if(!t.adjusted && (!apply || t.weight<=0 || t.weight>=1))continue;
                if(!t.light)continue;
                if(apply && !t.adjusted && t.weight>0 && t.weight<1){
                    t.level=t.light.intensity;
                    t.light.intensity=t.level*t.weight;
                    t.adjusted=true;
                }else if(!apply && t.adjusted){
                    t.light.intensity=t.level;
                    t.adjusted=false;
                }
            }
        }
        void ResetRange(){
            if(!rangeTrial)return;
            Attenuate(false);
            for(int i=firstLight;i<targets.Count;i++){
                Target t=targets[i];
                if(t.dark && !t.hidden && t.light)t.light.enabled=true;
                t.dark=false;
            }
        }
        // Guard only. The reference restores the previous lighting treatment.
        internal void ReferenceRange(bool restore){
            if(!rangeTrial)return;
            for(int i=firstLight;i<targets.Count;i++){
                Target t=targets[i];
                if(t.dark && t.light)t.light.enabled=restore && (geometryOnly || hits[i]<0);
                if(t.adjusted && t.light)t.light.intensity=restore?t.level:t.level*t.weight;
            }
        }
        // Sample only this private trial. No file I/O in the measurement window.
        readonly int[] coverage=new int[420*6];
        int used,requestedFrame,late,peakAge,ageSum,ageOverOne;
        readonly int[] expires=new int[32];
        long duration,queryTotal,queryMax;
        internal void Pair(Vector3 origin,Quaternion heading,float[] data,int frame,Vector3 player)
        {
            if(windPatches.Count>0)WindRange(origin);
            if(cards!=null)cards.Update(stock.transform.position);
            if(geometryOnly){
                if(FireSurface.Surface)FireSurface.Refresh(stock,origin,heading,data);
                if(trees)RetireNear();
                if(rangeTrial)Range(origin);
                return;
            }
            Vector3 a=new Vector3(data[3],data[7],data[11])*2f;
            Vector3 b=new Vector3(data[19],data[23],data[27])*2f;
            Vector3 here=origin+heading*((a+b)*.5f);
            if(!((a-b).sqrMagnitude<=.22f*.22f && here.sqrMagnitude<1e10f)){
                Show();
                ResetRange();
                OriginalLights(true);
                for(int i=firstLight;i<targets.Count;i++)targets[i].vertex=false;
                return;
            }
            if(thread==null){
                pending=(int[])hits.Clone();
                wake=new System.Threading.AutoResetEvent(false);
                thread=new System.Threading.Thread(new System.Threading.ThreadStart(Work));
                thread.IsBackground=true;
                thread.Start();
            }
            if(trees)RetireNear();
            if(failed)throw new InvalidOperationException("Night query rejected");
            if(!busy){
                // Both eyes fit inside .52 only up to .40 midpoint motion
                // plus .11 per eye. Reject late results, even after a reset.
                if(submitted && (here-requested).sqrMagnitude<=.16f){
                    checkedAt=requested;
                    Array.Copy(pending,hits,hits.Length);
                    hiddenMeshes=hiddenLights=0;
                    for(int i=0;i<hits.Length;i++){
                        bool hide=hits[i]>=0;
                        targets[i].Hide(hide);
                        if(hide){if(i<firstLight)hiddenMeshes++;else hiddenLights++;}
                    }
                    ++applied;
                    int age=frame-requestedFrame;
                    if(age>1)ageOverOne++;
                    if(age>peakAge)peakAge=age;
                    ageSum+=age;
                    queryTotal+=duration;
                    if(duration>queryMax)queryMax=duration;
                    valid=true;
                }
                else if(submitted)late++;
                submitted=false;
                if(!valid || (here-checkedAt).sqrMagnitude>.0064f){
                    if(!valid || (here-checkedAt).sqrMagnitude>1f)
                        for(int i=0;i<pending.Length;i++)pending[i]=-1;
                    requestedFrame=frame;
                    requested=here;
                    busy=true;
                    submitted=true;
                    wake.Set();
                }
            }
            if(valid && !((here-checkedAt).sqrMagnitude<=.16f)){
                Show();
                if(expired<expires.Length)expires[expired]=frame;
                expired++;
            }
            if(vertexTrial)Lights(here);
            // Walking can change lighting. Turning or leaning alone must not.
            if(rangeTrial)Range(player);
            if((frame&31)==0 && used<coverage.Length){
                coverage[used++]=frame;
                coverage[used++]=valid?hiddenMeshes:0;
                coverage[used++]=valid?hiddenLights:0;
                coverage[used++]=vertexLights;
                coverage[used++]=darkLights;
                coverage[used++]=fading;
            }
        }
        void Show()
        {
            foreach(Target t in targets)t.Hide(false);
            valid=false;
        }

        internal void OriginalLights(bool original)
        {
            if(!vertexTrial)return;
            for(int i=firstLight;i<targets.Count;i++){
                Target t=targets[i];
                if(t.vertex && t.light)
                    t.light.renderMode=original?LightRenderMode.ForcePixel:LightRenderMode.ForceVertex;
            }
        }

        // Only the guarded full-size control draws a reference camera.
        internal void Reference(bool show)
        {
            if(geometryOnly)return;
            if(!valid)throw new InvalidOperationException("Missing Night comparison coverage");
            for(int i=0;i<targets.Count;i++)if(hits[i]>=0)targets[i].Hide(!show);
            if(show)Evidence.Write("Night reference restored={0} meshes={1} lights={2} vertex={3}",
                hiddenMeshes+hiddenLights,hiddenMeshes,hiddenLights,vertexLights);
        }

        internal void Restore()
        {
            if(FireSurface.Surface)FireSurface.Stop();
            SetFoam(true);
            if(cards!=null){cards.Restore();Evidence.Write("Valley cards restored");}
            if(compactFoam){Obj.Destroy(compactFoam);Evidence.Write("River foam restored");}
            if(wake!=null){
                stopping=true;
                wake.Set();
                if(thread!=null && thread.IsAlive)thread.Join();
                wake.Close();
                wake=null;
            }
            Show();
            ResetRange();
            OriginalLights(true);
            long hz;
            QueryPerformanceFrequency(out hz);
            Evidence.Write("Night worker late={0} ageFrames={1} peakAge={2} overOne={3} totalTicks={4} peakTicks={5} hz={6}",
                late,ageSum,peakAge,ageOverOne,queryTotal,queryMax,hz);
            for(int i=0;i<expired && i<expires.Length;i++)Evidence.Write("Night expiry frame={0}",expires[i]);
            if(scenery.Count>0){
                DisposeScenery();
                Evidence.Write("Night scenery restored");
            }
            if(trees){
                foreach(Cell cell in cells)cell.Dispose();
                if(hillside)Evidence.Write("Hillside cached poses={0}",refrozen);
                Evidence.Write("Night trees retired={0} restored={1}",retired,treeCount-retired);
            }
            for(int i=0;i<used;i+=6)
                Evidence.Write("Night frame={0} meshes={1} lights={2} vertex={3} dark={4} fading={5}",
                    coverage[i],coverage[i+1],coverage[i+2],coverage[i+3],coverage[i+4],coverage[i+5]);
            Evidence.Write("Night updates={0} expired={1} lastMeshes={2} lastLights={3} lastVertex={4}",
                applied,expired,hiddenMeshes,hiddenLights,vertexLights);
        }
    }
}
