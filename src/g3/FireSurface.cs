
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ShelterVR.G1B
{
    // In the original fire material the texture follows undivided clip XY.
    // Fix the scale and upright axes once for the whole fire field. The
    // actual position/depth still uses the active eye's full MVP.
    public static class FireSurface
    {
        internal static Material Surface, Template;
        internal static Shader Original;
        internal static Renderer Example, Second;
        private const string Code=@"Shader ""ShelterVR/Fire"" {
Properties {
 _MainTex (""Pattern"", 2D) = ""white"" {}
 _TintColor (""Tint"", Color) = (1,1,1,1)
 _Scale (""Scale"", Float) = 1
 _OffsetX (""Scroll U"", Float) = 0
 _OffsetY (""Scroll V"", Float) = 0
 _AnchorU (""U"", Vector) = (1,0,0,0)
 _AnchorV (""V"", Vector) = (0,1,0,0)
}
SubShader {
 Tags { ""Queue""=""Transparent"" ""RenderType""=""Opaque"" }
 Pass {
 Fog { Mode Off }
 Program ""vp"" {
 SubProgram ""opengl "" {
 Bind ""vertex"" Vertex
 Matrix 0 [_Object2World]
 Vector 4 [_AnchorU]
 Vector 5 [_AnchorV]
 Float 6 [_Scale]
 Float 7 [_OffsetX]
 Float 8 [_OffsetY]
 ""!!ARBvp1.0
PARAM eye[4] = { state.matrix.mvp };
PARAM world[4] = { program.local[0..3] };
TEMP pos, uv, scroll;
DP4 result.position.x, eye[0], vertex.position;
DP4 result.position.y, eye[1], vertex.position;
DP4 result.position.z, eye[2], vertex.position;
DP4 result.position.w, eye[3], vertex.position;
DP4 pos.x, world[0], vertex.position;
DP4 pos.y, world[1], vertex.position;
DP4 pos.z, world[2], vertex.position;
DP4 pos.w, world[3], vertex.position;
DP4 uv.x, program.local[4], pos;
DP4 uv.y, program.local[5], pos;
MOV scroll.x, program.local[7].x;
MOV scroll.y, program.local[8].x;
MAD result.texcoord[0].xy, uv, program.local[6].x, scroll;
END
""
 }
 }
 Program ""fp"" {
 SubProgram ""opengl "" {
 Vector 0 [_TintColor]
 SetTexture 0 [_MainTex] 2D
 ""!!ARBfp1.0
TEMP sampleColor;
TEX sampleColor, fragment.texcoord[0], texture[0], 2D;
MUL result.color, sampleColor, program.local[0];
END
""
 }
 }
 }
}
}";
        internal static void Begin(Matrix4x4 projection)
        {
            End();
            if(Application.loadedLevelName!="02_Fire_01")return;
            int count=0;
            float nearest=float.MaxValue;
            foreach(Renderer renderer in Object.FindObjectsOfType(typeof(MeshRenderer))){
                Material m=renderer.sharedMaterial;
                if(!m || !m.shader || m.name!="fire01")continue;
                if(count==0)Evidence.Write("flame source={0} shader={1} texture={2}",m.name,m.shader.name,m.mainTexture?m.mainTexture.name:"none");
                if(m.shader.name!="Custom/Global UV-Mapped Diffuse" || !m.mainTexture)continue;
                if(Surface && Surface!=m){End();Evidence.Write("flame ambiguous material");return;}
                Surface=m;
                ++count;
                if(!ChapterProof.Images || !renderer.enabled || renderer.bounds.extents.sqrMagnitude<.01f)continue;
                float distance=(renderer.bounds.center-new Vector3(-368,20,-320)).sqrMagnitude;
                if(distance<nearest){Example=renderer;nearest=distance;}
            }
            if(Example)foreach(Renderer renderer in Object.FindObjectsOfType(typeof(MeshRenderer))){
                if(renderer==Example || !renderer.enabled || renderer.sharedMaterial!=Surface ||
                    renderer.bounds.extents.sqrMagnitude<.1f || renderer.name==Example.name)continue;
                Second=renderer;break;
            }
            if(!Surface){Evidence.Write("flame original material unavailable");return;}
            Template=new Material(Code);
            if(!Template.shader || !Template.shader.isSupported || Template.shader.name!="ShelterVR/Fire"){
                Evidence.Write("flame shader unsupported");End();return;
            }
            Original=Surface.shader;
            Surface.shader=Template.shader;
            // Shared upright world plane. A diagonal horizontal axis keeps
            // detail along both X and Z, across the two main fire fronts.
            // Pure mesh-local UVs would spin with Fire.Update's random turns.
            // Use only lens scale, never the eye offsets, orbit or head pose.
            float u=projection.m00*Mathf.Sqrt(.5f);
            Surface.SetVector("_AnchorU",new Vector4(u,0,-u,0));
            Surface.SetVector("_AnchorV",new Vector4(0,projection.m11,0,0));
            Evidence.Write("flame world plane u={0} v={1}",u,projection.m11);
            Evidence.Write("flame shared projection renderers={0} scale={1} y={2}",count,Surface.GetFloat("_Scale"),Surface.GetFloat("_OffsetY"));
        }
        internal static void Set(Matrix4x4 projection,Vector3 origin,Quaternion basis)
        {
            Set(projection*Matrix4x4.TRS(origin,basis,new Vector3(1,1,-1)).inverse);
        }
        internal static void Set(Matrix4x4 anchor)
        {
            Surface.SetVector("_AnchorU",anchor.GetRow(0));
            Surface.SetVector("_AnchorV",anchor.GetRow(1));
        }
        // The pinned player does not batch these animated meshes. Store exact
        // local positions and a matrix slot, with one palette per spatial tile.
        // World-space pattern and per-eye MVP use the same completed transform.
        sealed class Flame {
            internal MeshRenderer r;
            internal Transform t;
            internal Vector3[] v;
            internal int start;
            internal string x,y,z;
            internal void Set(Material mat,Matrix4x4 m){
                mat.SetVector(x,m.GetRow(0));mat.SetVector(y,m.GetRow(1));mat.SetVector(z,m.GetRow(2));
            }
            internal Matrix4x4 last;
            internal bool shown;
            internal bool active,virtualized,candidate;
            internal Bounds local;
            internal Vector3 c;
            internal float radius;
            internal void Bounds(Matrix4x4 m){
                c=m.MultiplyPoint3x4(local.center);
                Vector3 a=local.extents;
                float x=Mathf.Abs(m.m00)*a.x+Mathf.Abs(m.m01)*a.y+Mathf.Abs(m.m02)*a.z;
                float y=Mathf.Abs(m.m10)*a.x+Mathf.Abs(m.m11)*a.y+Mathf.Abs(m.m12)*a.z;
                float z=Mathf.Abs(m.m20)*a.x+Mathf.Abs(m.m21)*a.y+Mathf.Abs(m.m22)*a.z;
                radius=Mathf.Sqrt(x*x+y*y+z*z)+2;
            }
        }
        sealed class Tile {
            internal List<Flame> pieces=new List<Flame>();
            internal List<int> ix=new List<int>();
            internal int size;
            internal Material paint;
            internal Vector3[] vertices;
            internal Mesh mesh;
            internal MeshRenderer draw;
            internal bool active;
            internal void Refresh(){
                int alive=0;
                foreach(Flame f in pieces){
                    bool shown=f.virtualized || f.r.enabled;
                    if(!shown){
                        if(f.shown){
                            f.Set(paint,new Matrix4x4());f.shown=false;
                        }
                        continue;
                    }
                    ++alive;
                    Matrix4x4 m=f.t.localToWorldMatrix;
                    if(f.shown && m.m00==f.last.m00 && m.m01==f.last.m01 && m.m02==f.last.m02 &&
                       m.m10==f.last.m10 && m.m11==f.last.m11 && m.m12==f.last.m12 &&
                       m.m20==f.last.m20 && m.m21==f.last.m21 && m.m22==f.last.m22 &&
                       m.m03==f.last.m03 && m.m13==f.last.m13 && m.m23==f.last.m23)continue;
                    f.shown=true;f.last=m;
                    if(f.candidate)f.Bounds(m);
                    f.Set(paint,m);
                }
                if(alive>0){
                    paint.SetFloat("_OffsetX",offsetX);
                    paint.SetFloat("_OffsetY",offsetY);
                }
                active=alive>0;
                if(draw.enabled!=active)draw.enabled=active;
            }
        }
        static List<Tile> patches;
        static Material proxy,master;
        // Nine fixed parameters plus three rows per source. Fall back to
        // the 96-parameter variant on implementations rejecting the wider one.
        const int capacity=76,compact=28;
        static float offsetX,offsetY;
        static string Palette(int slots){
            string fields="Bind \"texcoord\" TexCoord0\n";
            for(int i=0;i<slots*3;i++)fields+=" Vector "+(9+i)+" [_F"+i+"]\n";
            string code=Code.Replace("ShelterVR/Fire","ShelterVR/Field").Replace("Matrix 0 [_Object2World]",fields);
            int start=code.IndexOf("PARAM world[4]");
            return code.Substring(0,start)+"PARAM bone["+(3*slots)+"] = { program.local[9.."+(8+3*slots)+@"] };
ADDRESS index;
TEMP pos, uv, scroll;
ARL index.x, vertex.texcoord[0].x;
DP4 pos.x, bone[index.x+0], vertex.position;
DP4 pos.y, bone[index.x+1], vertex.position;
DP4 pos.z, bone[index.x+2], vertex.position;
MOV pos.w, 1.0;
DP4 result.position.x, eye[0], pos;
DP4 result.position.y, eye[1], pos;
DP4 result.position.z, eye[2], pos;
DP4 result.position.w, eye[3], pos;
"+code.Substring(code.IndexOf("DP4 uv.x"));
        }
        // Re-sampling a paused collision track dirties the static physics tree.
        // Preserve the sampled pose. Wake at the original speed setter before
        // the stock animation system advances the clip.
        static readonly List<Animation> paused=new List<Animation>();
        static void ParkTrees(){
            foreach(Component driver in Object.FindObjectsOfType(typeof(MonoBehaviour))){
                string name=driver.GetType().Name;
                Animation a;
                if(name=="FireArea")a=Read(driver,"_playAnimation") as Animation;
                else if(name=="TriggeredAnimation")a=driver.animation;
                else continue;
                if(!a || !a.enabled || a.name!="burningTree02" || !a.clip || a.clip.name!="Take 001")continue;
                AnimationState s=a[a.clip.name];
                if(s==null || !s.enabled || s.speed!=0f || s.time!=0f || s.weight!=1f ||
                   a.GetComponentsInChildren(typeof(Collider)).Length!=1)continue;
                paused.Add(a);
                s.enabled=false;
                Evidence.Write("Fire held {0} {1}",name,a.transform.position);
            }
        }
        public static void SetTreeSpeed(AnimationState state,float speed){
            state.speed=speed;
            for(int i=paused.Count-1;i>=0;i--){
                Animation a=paused[i];
                if(!a || !a.clip){paused.RemoveAt(i);continue;}
                AnimationState s=a[a.clip.name];
                if(s.speed==0f)continue;
                s.enabled=true;
                paused.RemoveAt(i);
                Evidence.Write("Fire resumed speed={0} at={1}",s.speed,s.time);
            }
        }
        internal static void Join(){
            patches=new List<Tile>();
            foreach(Component actor in Object.FindObjectsOfType(typeof(MonoBehaviour))){
                string name=actor.GetType().Name;
                if(name=="PlayerPhysics")mother=actor;
                if(name=="LevelTrigger")gate=actor;
            }
            int slots=capacity;
            master=new Material(Palette(slots));
            if(!master.shader || !master.shader.isSupported || master.shader.name!="ShelterVR/Field"){
                Object.Destroy(master);
                slots=compact;master=new Material(Palette(slots));
            }
            if(!master.shader || !master.shader.isSupported || master.shader.name!="ShelterVR/Field")
                throw new System.InvalidOperationException("Unsupported Fire field program");
            master.mainTexture=Surface.mainTexture;
            master.SetFloat("_Scale",Surface.GetFloat("_Scale"));
            master.SetVector("_AnchorU",Surface.GetVector("_AnchorU"));
            master.SetVector("_AnchorV",Surface.GetVector("_AnchorV"));
            master.SetColor("_TintColor",Surface.GetColor("_TintColor"));
            int admitted=0;
            var bins=new Dictionary<int,Tile>();
            var pts=new Dictionary<Mesh,Vector3[]>();
            var tri=new Dictionary<Mesh,int[]>();
            foreach(MeshRenderer r in Object.FindObjectsOfType(typeof(MeshRenderer))){
                if(r.sharedMaterial!=Surface)continue;
                MeshFilter filter=(MeshFilter)r.GetComponent(typeof(MeshFilter));
                Mesh m=filter?filter.sharedMesh:null;
                if(!m || m.subMeshCount!=1 || r.isPartOfStaticBatch || r.gameObject.layer!=0 ||
                   !((m.name=="fire01" || m.name=="fire03") && m.vertexCount==156 ||
                      m.name=="fire02" && m.vertexCount==134) || !r.GetComponent("Fire"))continue;
                ++admitted;
                if(!pts.ContainsKey(m)){
                    var x=new Dictionary<Vector3,int>();
                    var v=new List<Vector3>();var t=m.triangles;var p=m.vertices;
                    for(int i=0;i<t.Length;++i){
                        Vector3 q=p[t[i]];
                        if(!x.ContainsKey(q)){x[q]=v.Count;v.Add(q);}
                        t[i]=x[q];
                    }
                    pts[m]=v.ToArray();tri[m]=t;
                }
                var pos=r.transform.position;
                int key=Mathf.FloorToInt(pos.x/80)*4096+Mathf.FloorToInt(pos.z/80);
                Tile tile;
                if(!bins.TryGetValue(key,out tile) || tile.pieces.Count==slots){bins[key]=tile=new Tile();patches.Add(tile);}
                int row=tile.pieces.Count*3;
                tile.pieces.Add(new Flame{local=m.bounds,r=r,t=r.transform,v=pts[m],x="_F"+row,y="_F"+(row+1),z="_F"+(row+2),start=tile.size});
                foreach(int id in tri[m])tile.ix.Add(tile.size+id);
                tile.size+=pts[m].Length;
            }
            if(admitted!=3329)throw new System.InvalidOperationException("Unexpected Fire inventory");
            // Keep the original bounds and visibility callbacks driving Fire.Update.
            // Only the grouped mesh supplies the forward pass. No shadow pass.
            proxy=new Material("Shader \"ShelterVR/NoForward\" { SubShader { Pass { Tags { \"LightMode\"=\"PrePassBase\" } } } }");
            if(!proxy.shader || !proxy.shader.isSupported || proxy.shader.name!="ShelterVR/NoForward")
                throw new System.InvalidOperationException("Unsupported Fire visibility program");
            foreach(var b in patches){
                b.vertices=new Vector3[b.size];
                b.mesh=new Mesh();
                var bounds=new Bounds(b.pieces[0].t.position,Vector3.zero);
                var uv=new Vector2[b.size];
                int slot=0;
                b.paint=new Material(master);
                foreach(var f in b.pieces){
                    Attach(f);bounds.Encapsulate(f.t.position);f.r.sharedMaterial=proxy;
                    System.Array.Copy(f.v,0,b.vertices,f.start,f.v.Length);
                    for(int k=0;k<f.v.Length;k++)uv[f.start+k]=new Vector2(slot*3,0);
                    f.Set(b.paint,new Matrix4x4());++slot;
                }
                bounds.Expand(40f);
                b.mesh.vertices=b.vertices;b.mesh.uv=uv;b.mesh.triangles=b.ix.ToArray();b.mesh.bounds=bounds;
                var g=new GameObject("Fire field");
                b.draw=(MeshRenderer)g.AddComponent(typeof(MeshRenderer));
                ((MeshFilter)g.AddComponent(typeof(MeshFilter))).sharedMesh=b.mesh;
                b.draw.castShadows=false;b.draw.receiveShadows=false;
                b.draw.sharedMaterial=b.paint;
                b.ix=null;b.vertices=null;
            }
            ParkTrees();
            try{
                Clouds();
                Evidence.Write("Fire air systems={0} advancing={1}",clouds.Count,link.Count);
            }catch(System.Exception ex){
                StopClouds();
                Evidence.Write("Airborne fallback {0}",ex.Message);
            }
            Evidence.Write("Fire field sources={0} tiles={1} capacity={2}",admitted,patches.Count,slots);
        }
        // Keep ordinary Unity visibility at the frustum boundaries, on all
        // pre-existing sources and through first exposure. An advancing-front
        // flame only qualifies after its own real OnBecameVisible.
        static Dictionary<int,Flame> link=new Dictionary<int,Flame>();
        static void Attach(Flame f){
            f.candidate=!f.r.enabled;
            if(f.candidate)link.Add(f.r.GetInstanceID(),f);
        }
        struct Plane {
            float x,y,z,w;
            internal Plane(Vector4 v) {
                float u=1f/Mathf.Sqrt(v.x*v.x+v.y*v.y+v.z*v.z);
                x=v.x*u;y=v.y*u;z=v.z*u;w=v.w*u;
            }
            internal bool Contains(ref Vector3 v,float margin){
                return x*v.x+y*v.y+z*v.z+w>margin;
            }
        }
        static Plane[] planes=new Plane[12];
        static bool Interior(Flame f,int first){
            for(int k=first;k<first+6;k++)if(!planes[k].Contains(ref f.c,f.radius))return false;
            return true;
        }
        static void CameraCheck(Vector3 origin,Quaternion heading,Matrix4x4 projection,float[] data){
            // Same pose, optical coefficients and game units as Gameplay.Draw.
            // No check here culls a flame. Only its no-forward callback proxy
            // can sleep while the entire padded bounds remain in either eye.
            for(int i=0;i<2;i++){
                int n=i*16;
                Vector3 position=origin+heading*new Vector3(data[n+3],data[n+7],data[n+11])*2f;
                Quaternion rotation=heading*Quaternion.LookRotation(new Vector3(data[n+2],data[n+6],data[n+10]),
                    new Vector3(data[n+1],data[n+5],data[n+9]));
                projection.m00=data[n+12];projection.m11=data[n+13];
                projection.m02=data[n+14];projection.m12=data[n+15];
                Matrix4x4 m=projection*Matrix4x4.TRS(position,rotation,new Vector3(1,1,-1)).inverse;
                for(int k=0;k<3;k++){
                    planes[6*i+2*k]=new Plane(m.GetRow(3)+m.GetRow(k));
                    planes[6*i+2*k+1]=new Plane(m.GetRow(3)-m.GetRow(k));
                }
            }
            foreach(var b in patches)foreach(var f in b.pieces){
                if(!f.candidate || !f.shown)continue;
                bool stable=(f.virtualized || f.active) && (Interior(f,0) || Interior(f,6));
                if(stable!=f.virtualized){
                    f.r.enabled=!stable;
                    f.virtualized=stable;
                }
            }
        }
        // Fire.Update still owns its timer, random turns and scale. Never
        // overwrite its real callback bit. Re-arm Unity before crossing an edge.
        public static bool Show(Renderer source,bool enabled,bool update){
            Flame f;
            if(patches!=null && link.TryGetValue(source.GetInstanceID(),out f)){
                f.active=update;
                if(f.virtualized){
                    if(!enabled)f.virtualized=false;
                    return true;
                }
            }
            source.enabled=enabled;
            return update;
        }
        // Only the pinned, world-space soot and spark strips. Keep the original
        // emitter, particle order and transparent sort bounds. Pack one live
        // sample for the pair, then turn each sprite and apply Unity's near
        // size clamp in the actual eye basis (including asymmetric lenses).
        const string Billboard=@"Shader ""ShelterVR/Airborne"" {
Properties {
 _MainTex (""Particle"", 2D) = ""white"" {}
 _TintColor (""Tint"", Color) = (.5,.5,.5,.5)
}
SubShader {
 Tags { ""Queue""=""Transparent"" ""IgnoreProjector""=""True"" ""RenderType""=""Transparent"" }
 Pass {
 Blend SrcAlpha OneMinusSrcAlpha
 ColorMask RGB
 Cull Off Lighting Off ZWrite Off
 Program ""vp"" {
 SubProgram ""opengl "" {
 Bind ""vertex"" Vertex
 Bind ""color"" Color
 Bind ""texcoord"" TexCoord0
 Bind ""texcoord1"" TexCoord1
 ""!!ARBvp1.0
PARAM view[4] = { state.matrix.modelview };
PARAM lens[4] = { state.matrix.projection };
TEMP p, s;
DP4 p.x, view[0], vertex.position;
DP4 p.y, view[1], vertex.position;
DP4 p.z, view[2], vertex.position;
MOV p.w, 1.0;
RCP s.x, lens[0].x;
MUL s.x, s.x, -p.z;
MUL s.x, s.x, 0.2;
MIN s.x, s.x, 0.5;
MAD p.xy, vertex.texcoord[1], s.x, p;
DP4 result.position.x, lens[0], p;
DP4 result.position.y, lens[1], p;
DP4 result.position.z, lens[2], p;
DP4 result.position.w, lens[3], p;
MOV result.fogcoord.x, -p.z;
MOV result.color, vertex.color;
MOV result.texcoord[0], vertex.texcoord[0];
END
""
 }
 }
 Program ""fp"" {
 SubProgram ""opengl "" {
 Vector 0 [_TintColor]
 SetTexture 0 [_MainTex] 2D
 ""!!ARBfp1.0
TEMP t;
TEX t, fragment.texcoord[0], texture[0], 2D;
MUL t, t, fragment.color;
MUL t, t, program.local[0];
ADD result.color, t, t;
END
""
 }
 }
 }
}
}";
        sealed class Cloud {
            internal ParticleSystem emitter;
            internal ParticleSystemRenderer source;
            internal MeshRenderer draw;
            internal Mesh mesh;
            internal ParticleSystem.Particle[] parts;
            Vector3[] world;
            Vector2[] corners,uv;
            Color32[] colors;
            internal void Start(int count){
                var g=new GameObject("Airborne");g.layer=source.gameObject.layer;
                draw=(MeshRenderer)g.AddComponent(typeof(MeshRenderer));
                mesh=new Mesh();
                ((MeshFilter)g.AddComponent(typeof(MeshFilter))).sharedMesh=mesh;
                draw.castShadows=false;draw.receiveShadows=false;draw.enabled=false;
                material=new Material(Billboard);
                Material m=source.sharedMaterial;
                material.CopyPropertiesFromMaterial(m);
                if(!material.shader || !material.shader.isSupported || material.shader.name!="ShelterVR/Airborne" ||
                    material.mainTexture!=m.mainTexture)throw new System.InvalidOperationException("Unsupported airborne shader");
                draw.sharedMaterial=material;
                parts=new ParticleSystem.Particle[count];
                world=new Vector3[4*count];corners=new Vector2[4*count];
                uv=new Vector2[4*count];colors=new Color32[4*count];
                int[] ix=new int[6*count];
                for(int k=0,i=0;k<ix.Length;k+=6,i+=4){
                    ix[k]=i;ix[k+1]=i+1;ix[k+2]=i+2;
                    ix[k+3]=i;ix[k+4]=i+2;ix[k+5]=i+3;
                }
                mesh.vertices=world;mesh.triangles=ix;
            }

            Material material;
            int last;
            internal void Control(bool original){
                if(last==0)return;
                if(source)source.enabled=original;
                if(draw)draw.enabled=!original;
            }
            internal void Update(){
                if(!emitter || !source || !source.gameObject.active || emitter.particleCount>parts.Length){
                    Control(true);last=0;return;
                }
                if(last==0 && !source.enabled)return;
                int n=emitter.GetParticles(parts);
                if(n==0){
                    Control(true);last=0;return;
                }
                for(int k=0,j=0;k<n;++k,j+=4){
                    ParticleSystem.Particle p=parts[k];
                    Vector3 pos=p.position;
                    world[j]=world[j+1]=world[j+2]=world[j+3]=pos;
                    float angle=p.rotation*Mathf.Deg2Rad;
                    float x=Mathf.Cos(angle)*.5f,y=Mathf.Sin(angle)*.5f;
                    corners[j]=new Vector2(y-x,x+y);corners[j+1]=new Vector2(x+y,x-y);
                    corners[j+2]=new Vector2(x-y,-x-y);corners[j+3]=new Vector2(-x-y,y-x);
                    // Authored four-column sheet. Random constant in [1/4,1]
                    // sampled over fifty cycles, independent of particle age.
                    float r=p.randomValue;
                    float frame=((1-r)*.25f+r)*50f;
                    float u=(int)((frame-(int)frame)*4)*.25f;
                    uv[j]=new Vector2(u,1);uv[j+1]=new Vector2(u+.25f,1);
                    uv[j+2]=new Vector2(u+.25f,0);uv[j+3]=new Vector2(u,0);
                    Color32 c=p.color;
                    // Two authored opacity ramps in normalized lifetime ticks.
                    float age=1-p.lifetime/p.startLifetime;
                    c.a=(byte)(c.a*Mathf.Clamp01(Mathf.Min(age*(65535f/9252),(1-age)*(65535f/5782))));
                    colors[j]=colors[j+1]=colors[j+2]=colors[j+3]=c;
                }
                if(n<last || last==0)System.Array.Clear(colors,n*4,(parts.Length-n)*4);
                last=n;
                mesh.vertices=world;mesh.uv=uv;mesh.uv2=corners;mesh.colors32=colors;
                mesh.bounds=source.bounds;
                if(source.enabled)source.enabled=false;
                if(!draw.enabled)draw.enabled=true;
            }
            internal void Stop(){
                Control(true);
                if(draw){draw.enabled=false; Object.Destroy(draw.gameObject);}
                if(mesh)Object.Destroy(mesh);
                if(material)Object.Destroy(material);
            }
        }
        static List<Cloud> clouds=new List<Cloud>();
        internal static void CloudControl(bool original){
            foreach(Cloud c in clouds)c.Control(original);
        }
        static void Clouds(){
            foreach(ParticleSystemRenderer p in Object.FindObjectsOfType(typeof(ParticleSystemRenderer))){
                if(!p.enabled || !p.sharedMaterial || !p.sharedMaterial.mainTexture || !p.particleSystem ||
                    p.sharedMaterial.shader.name!="Particles/Alpha Blended" || p.maxParticleSize!=.1f ||
                    !(p.name=="sot01" && p.sharedMaterial.name=="ParticleSot01" && p.sharedMaterial.mainTexture.name=="SotParticle01" ||
                      p.name=="sparks01" && p.sharedMaterial.name=="ParticleSparks01" && p.sharedMaterial.mainTexture.name=="sparkParticle01"))continue;
                Cloud c=new Cloud { emitter=p.particleSystem,source=p };
                clouds.Add(c);c.Start(p.name=="sot01"?700:600);
            }
        }

        static void StopClouds(){
            foreach(Cloud c in clouds)c.Stop();
            clouds.Clear();
        }
        internal static void Refresh(Camera camera,Vector3 origin,Quaternion heading,float[] data){
            if(patches==null)return;
            Watch();
            try{foreach(Cloud c in clouds)c.Update();}
            catch(System.Exception ex){
                StopClouds();Evidence.Write("Airborne fallback {0}",ex.Message);
            }
            offsetX=Surface.GetFloat("_OffsetX");offsetY=Surface.GetFloat("_OffsetY");
            foreach(var b in patches)b.Refresh();
            CameraCheck(origin,heading,camera.projectionMatrix,data);
        }
        internal static void Reference(bool original){
            if(patches==null)return;
            CloudControl(original);
            foreach(var b in patches){
                b.draw.enabled=!original && b.active;
                foreach(var f in b.pieces){
                    if(f.virtualized)f.r.enabled=original;
                    f.r.sharedMaterial=original?Surface:proxy;
                }
            }
        }
        internal static void Stop(){
            // LevelWasLoaded runs after the old native clip handles expire.
            foreach(Animation a in paused)if(a && a.clip)a[a.clip.name].enabled=true;
            paused.Clear();
            StopClouds();link.Clear();
            mother=gate=null;nextCheck=checks=0;
            if(patches!=null){
                foreach(var b in patches){
                    if(b.draw){b.draw.enabled=false;Object.Destroy(b.draw.gameObject);}
                    if(b.mesh)Object.Destroy(b.mesh);
                    if(b.paint)Object.Destroy(b.paint);
                    foreach(var f in b.pieces)if(f.r){
                        f.r.sharedMaterial=Surface;
                        if(f.virtualized)f.r.enabled=true;
                    }
                }
                if(proxy)Object.Destroy(proxy);
                if(master)Object.Destroy(master);
                proxy=master=null;
                patches=null;
                Evidence.Write("Fire field restored");
            }
        }
        // Short private trace of the actual registered family at the cliff and exit.
        // Trigger membership is observed only. Never move an actor or alter the save.
        static Component mother,gate;
        static int nextCheck,checks;
        static object Read(Component owner,string name){
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
            return owner.GetType().GetField(name,flags).GetValue(owner);
        }
        static void Watch(){
            if(!mother || !gate || checks>=48 || Time.frameCount<nextCheck)return;
            nextCheck=Time.frameCount+200;
            Vector3 p=mother.transform.position;
            if(p.z>-435 || p.x> -220 || (p.x> -330 && checks>=8))return;
            try{
                var family=(System.Collections.IList)Read(mother,"_children");
                var inside=(System.Collections.IList)Read(gate,"_children");
                string line="Fire exit "+Time.frameCount+" "+p+" registered="+family.Count+" inside="+inside.Count;
                foreach(Component c in family){
                    if(!c){line+=" missing";continue;}
                    line+=" "+c.GetInstanceID()+":"+c.transform.position+"/"+Read(c,"_currentState")+
                        "/"+(inside.Contains(c)?"in":"out")+"/"+c.GetType().GetMethod("IsStarving",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).Invoke(c,null);
                }
                Evidence.Write(line);
                ++checks;
            }catch(System.Exception e){Evidence.Write("Fire trace stopped "+e.Message);checks=48;}
        }
        internal static void End()
        {
            Stop();
            if(Surface && Original && Template && Surface.shader==Template.shader)Surface.shader=Original;
            if(Template)Object.Destroy(Template);
            Original=null;Surface=Template=null;Example=Second=null;
        }
    }
}
