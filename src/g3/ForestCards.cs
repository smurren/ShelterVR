using System;
using System.Collections.Generic;
using UnityEngine;
using Obj=UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Vertical four-vertex plants. The original Billboard looks along world up,
    // with local Y towards the authored camera. Neither eye owns that rotation.
    sealed class ForestCards {
        sealed class Patch {
            internal readonly List<MeshRenderer> originals=new List<MeshRenderer>();
            internal readonly List<MonoBehaviour> scripts=new List<MonoBehaviour>();
            MeshRenderer combined;
            internal int originalLayer;
            Mesh mesh;
            Vector3[] center,local,world,normal,source;
            internal void Create(Vector3 camera,bool extended){
                MeshRenderer first=originals[0];
                originalLayer=first.gameObject.layer;
                int count=originals.Count;
                center=new Vector3[count];
                local=new Vector3[count*4];world=new Vector3[count*4];normal=new Vector3[count*4];source=new Vector3[count*4];
                var uv=new Vector2[count*4];
                var indices=new int[count*6];
                for(int i=0;i<count;i++){
                    MeshRenderer r=originals[i];
                    Mesh m=((MeshFilter)r.GetComponent(typeof(MeshFilter))).sharedMesh;
                    Transform t=r.transform;
                    center[i]=t.position;
                    Vector3 scale=t.lossyScale;
                    Vector3[] p=m.vertices,n=m.normals;
                    int[] ix=m.GetTriangles(0);
                    if(ix.Length!=6 || !(scale.x>0 && scale.y>0 && scale.z>0))
                        throw new InvalidOperationException("Plant scale or topology");
                    for(int k=0;k<4;k++){
                        source[i*4+k]=Vector3.Scale(n[k],scale)/scale.x;
                        local[i*4+k]=Vector3.Scale(p[k],scale);
                    }
                    Array.Copy(m.uv,0,uv,i*4,4);
                    for(int k=0;k<6;k++)indices[i*6+k]=i*4+ix[k];
                }
                mesh=new Mesh();
                Face(camera);
                mesh.uv=uv;mesh.triangles=indices;
                GameObject g=new GameObject("Forest plants");
                combined=(MeshRenderer)g.AddComponent(typeof(MeshRenderer));
                // Only these decorative cutouts. The final meadow already
                // uses the ordinary unrestricted layer for the same family.
                g.layer=extended?0:first.gameObject.layer;
                ((MeshFilter)g.AddComponent(typeof(MeshFilter))).sharedMesh=mesh;
                combined.sharedMaterial=first.sharedMaterial;
                combined.castShadows=first.castShadows;
                combined.receiveShadows=first.receiveShadows;
            }
            Vector3 last;
            float threshold;
            internal void Face(Vector3 camera){
                // A single bound for the whole patch, from its nearest pivot
                // at the last exact update. Re-evaluate close plants every move.
                float dx=camera.x-last.x,dz=camera.z-last.z;
                if(dx*dx+dz*dz<threshold)return;
                last=camera;
                float nearest=1e12f;
                for(int i=0;i<center.Length;i++){
                    float x=camera.x-center[i].x,z=camera.z-center[i].z;
                    float l=x*x+z*z;
                    if(l<nearest)nearest=l;
                    if(l<1e-10f){z=1;x=0;l=1;}
                    float inv=1f/Mathf.Sqrt(l);
                    x*=inv;z*=inv;
                    for(int k=i*4;k<i*4+4;k++){
                        world[k].x=center[i].x-z*local[k].x+x*local[k].y;
                        world[k].y=center[i].y+local[k].z;
                        world[k].z=center[i].z+x*local[k].x+z*local[k].y;
                        normal[k].x=x*source[k].y-z*source[k].x;
                        normal[k].y=source[k].z;
                        normal[k].z=z*source[k].y+x*source[k].x;
                    }
                }
                // At most asin(.003) radians of orientation error at any
                // plant, including on a reversal. No temporal interpolation.
                threshold=nearest>30*30?nearest*.003f*.003f:0;
                mesh.vertices=world;mesh.normals=normal;
                mesh.RecalculateBounds();
            }
            internal void Original(bool show,Vector3 camera){
                if(combined)combined.enabled=!show;
                for(int i=0;i<originals.Count;i++){
                    MeshRenderer r=originals[i];
                    if(!r)continue;
                    if(show){
                        Transform t=r.transform;
                        t.LookAt(t.position+Vector3.up,(camera-t.position).normalized);
                    }
                    r.enabled=show;
                    if(scripts[i])scripts[i].enabled=show;
                }
            }
            internal void Dispose(){
                if(combined)Obj.Destroy(combined.gameObject);
                if(mesh)Obj.Destroy(mesh);
            }
        }
        readonly List<Patch> patches=new List<Patch>();
        Vector3 previous;
        bool active;
        internal static bool Foliage(string root){return root=="09_Foilage" || root=="09_Foliage";}
        internal bool Active { get{return active;} }
        internal void Build(Vector3 camera,bool includeUnrestricted){
            var groups=new Dictionary<string,Patch>();
            bool meadow=Environment.GetEnvironmentVariable("SHELTERVR_MEADOW")!="0";
            int count=0,extended=0;
            foreach(MeshRenderer r in Obj.FindObjectsOfType(typeof(MeshRenderer))){
                if(!r.enabled || r.isPartOfStaticBatch || r.lightmapIndex>=0 || r.useLightProbes)continue;
                int layer=r.gameObject.layer;
                if(layer!=11 && layer!=12 && !(includeUnrestricted && layer==0))continue;
                Material m=r.sharedMaterial;
                if(!m || (m.name!="dropwortS01" && m.name!="starryGrasswortS01" && m.name!="flowerS01") || m.shader.name!="Diffuse Simple Cutout" ||
                    m.renderQueue>2500 || r.sharedMaterials.Length!=1)continue;
                Transform t=r.transform;
                if(!Foliage(t.root.name) ||
                    !NightCover.Stationary(t,true))continue;
                MonoBehaviour b=r.GetComponent("Billboard") as MonoBehaviour;
                if(!b || !b.enabled || !(bool)b.GetType().GetField("_lockY",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).GetValue(b))continue;
                MeshFilter f=r.GetComponent(typeof(MeshFilter)) as MeshFilter;
                if(!f || !f.sharedMesh || f.sharedMesh.vertexCount!=4 || f.sharedMesh.subMeshCount!=1)continue;
                // Keep the finite-range control in small cells for its original cutoff.
                if(meadow && layer!=0)extended++;
                float span=layer!=0?(meadow?96:10):192;
                string key=m.GetInstanceID()+":"+layer+":"+r.castShadows+":"+r.receiveShadows+":"+Mathf.FloorToInt(t.position.x/span)+":"+Mathf.FloorToInt(t.position.z/span);
                Patch patch;
                if(!groups.TryGetValue(key,out patch))groups[key]=patch=new Patch();
                patch.originals.Add(r);
                patch.scripts.Add(b);
                count++;
            }
            if(count==0)return;
            foreach(Patch p in groups.Values){patches.Add(p);p.Create(camera,meadow);}
            previous=camera;active=true;
            Original(false);
            Evidence.Write("Valley cards plants={0} patches={1} extended={2}",count,patches.Count,extended);
        }
        internal void Update(Vector3 camera){
            if(previous.x==camera.x && previous.z==camera.z)return;
            foreach(Patch p in patches)p.Face(camera);
            previous=camera;
        }
        // Guarded paired replay only, while the original renderers are active.
        // Match the deliberate range extension without touching other layers or materials.
        internal void ReferenceRange(bool extended){
            foreach(Patch p in patches)if(p.originalLayer!=0)
                foreach(MeshRenderer r in p.originals)if(r)r.gameObject.layer=extended?0:p.originalLayer;
        }
        internal void Original(bool show){
            foreach(Patch p in patches)p.Original(show,previous);
        }
        internal void Restore(){
            if(active)Original(true);
            foreach(Patch p in patches)p.Dispose();
        }
    }
}
