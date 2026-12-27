using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Shared eligibility and exact Unity static batching for the pinned forest.
    // Gameplay uses qualified original renderers with compatible shader-space
    // transforms. Original renderers, materials and collider ownership remain.
    internal static class ForestBatch
    {
        internal struct Result
        {
            internal int eligible, affected, vertices, meshes, changed, boundsChanged, boundsOutside;
            internal long prepare, combine;
            internal float maxOutside, maxCenterShift;
        }

        internal struct GroupResult
        {
            internal int groups,eligible,affected,vertices,meshes,changed,boundsOutside;
            internal long prepare,combine;
        }

        private struct SourceState
        {
            internal Matrix4x4 transform;
            internal Material[] materials;
            internal MeshCollider collider;
            internal Mesh collisionMesh;
            internal Bounds bounds;
        }

        internal static bool Near(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; ++i)
            {
                float d = a[i] - b[i];
                if (Single.IsNaN(d) || Mathf.Abs(d) > .0001f) return false;
            }
            return true;
        }

        internal static bool ForestGeometry(Transform item, bool skin)
        {
            Transform child = null;
            for (Transform t = item; t; t = t.parent)
            {
                if (t.name == "01_Geometry" && !t.parent && child)
                {
                    string group = child.name;
                    if (skin) return group == "Trees" || group == "Reed";
                    return group == "UnderGrowth" || group == "Bushes" || group == "Grass" ||
                        group == "Moss" || group == "Roots" || group == "CaveRoots" ||
                        group == "Trees_Brush" || group == "Trees" || group == "Leafs" ||
                        group == "Rocks" || group == "Stumps" || group == "Walls" || group == "Cliffs" ||
                        group == "CaveRocks" || group == "_GROUND";
                }
                if (t.GetComponent(typeof(Animation)) || t.GetComponent(typeof(Rigidbody))) return false;
                foreach (Component c in t.GetComponents(typeof(MonoBehaviour)))
                {
                    if (!c) return false;
                    string type = c.GetType().Name;
                    if (type == "GroundTheme") continue; // stock data component, constructor only
                    if (t == item || (type != "Vegetation" && !(skin && type == "WindAffected"))) return false;
                }
                child = t;
            }
            return false;
        }

        internal static bool Materials(Renderer source, out bool wind)
        {
            wind = false;
            Material[] mats = source.sharedMaterials;
            if (mats == null || mats.Length == 0) return false;
            foreach (Material mat in mats)
            {
                if (!mat || !mat.shader || mat.renderQueue > 2500) return false;
                string name = mat.shader.name;
                if (name == "Wind/Diffuse" || name == "Wind/Diffuse Alpha Cutout")
                {
                    // Qualify the original wind program separately. Its world
                    // space displacement and object transforms need pixel checks.
                    wind = true;
                }
                else if (name != "Custom/DiffuseSimpleLighting" && name != "Custom/DiffuseSimpleLightingShaded" &&
                    name != "Diffuse Simple Cutout") return false;
            }
            return true;
        }

        internal static string Category(Material[] materials)
        {
            bool wind=false,cutout=false,shaded=false;
            foreach(Material material in materials)
            {
                switch(material.shader.name)
                {
                    case "Wind/Diffuse": wind=true; break;
                    case "Wind/Diffuse Alpha Cutout": cutout=true; break;
                    case "Custom/DiffuseSimpleLightingShaded": shaded=true; break;
                }
            }
            if(wind||(cutout&&shaded))return "wind-shade";
            if(cutout)return "wind-cut";
            return shaded?"shade":"plain";
        }

        internal static bool Uniform(Matrix4x4 matrix,out float scale,out bool rigid)
        {
            Vector3 x=matrix.MultiplyVector(Vector3.right),y=matrix.MultiplyVector(Vector3.up),
                z=matrix.MultiplyVector(Vector3.forward);
            float a=x.magnitude,b=y.magnitude,c=z.magnitude;
            scale=(a+b+c)/3;
            float orthogonality=Mathf.Max(Mathf.Abs(Vector3.Dot(x.normalized,y.normalized)),
                Mathf.Max(Mathf.Abs(Vector3.Dot(x.normalized,z.normalized)),Mathf.Abs(Vector3.Dot(y.normalized,z.normalized))));
            bool uniform=Vector3.Dot(Vector3.Cross(x,y),z)>0&&orthogonality<.0001f&&
                Mathf.Abs(a-b)<.0001f&&Mathf.Abs(a-c)<.0001f;
            rigid=uniform&&Mathf.Abs(a-1)<.0001f&&Mathf.Abs(b-1)<.0001f&&Mathf.Abs(c-1)<.0001f;
            return uniform;
        }

        internal static bool Wall(Renderer renderer,string group)
        {
            return renderer.gameObject.layer==10&&(group=="Walls"||group=="Cliffs"||group=="CaveRocks");
        }

        // The actual strip material steps at normal Y=0. Even tiny
        // transformed-normal rounding changes its appearance. The moss
        // mesh also has demonstrated overlapping surface/order differences.
        private static bool ArtCompatible(Renderer renderer,string group,Mesh mesh)
        {
            if(group=="Moss"&&mesh.name=="moss02")return false;
            foreach(Material material in renderer.sharedMaterials)
            {
                string shader=material.shader.name;
                if(shader=="Wind/Diffuse Alpha Cutout")return false;
                if(shader=="Custom/DiffuseSimpleLightingShaded"&&material.HasProperty("_ShadowAngle")&&
                    material.GetFloat("_ShadowAngle")<=.0001f)return false;
            }
            return true;
        }

        internal static bool Compatible(Renderer renderer,string group)
        {
            if(Wall(renderer,group))return true;
            if(renderer.lightmapIndex>=0)return false;
            Mesh mesh=((MeshFilter)renderer.GetComponent(typeof(MeshFilter))).sharedMesh;
            if(!ArtCompatible(renderer,group,mesh))return false;
            float scale;bool rigid;
            if(!Uniform(renderer.localToWorldMatrix,out scale,out rigid))return false;
            Material[] materials=renderer.sharedMaterials;
            return rigid||Category(materials)=="plain";
        }

        internal static bool Readable(Mesh mesh, Dictionary<Mesh, bool> readable)
        {
            bool value;
            if (!readable.TryGetValue(mesh, out value))
            {
                try { value = mesh.vertices.Length == mesh.vertexCount; }
                catch (Exception) { value = false; }
                readable.Add(mesh, value);
            }
            return value;
        }

        internal static bool BatchLicense()
        {
            // The older player has a license check on its static batching entry.
            // Query the actual player's capabilities before any request.
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo pro = typeof(Application).GetMethod("HasProLicense", flags);
            MethodInfo advanced = typeof(Application).GetMethod("HasAdvancedLicense", flags);
            if (pro == null || advanced == null || (!(bool)pro.Invoke(null, null) && !(bool)advanced.Invoke(null, null)))
            {
                return false;
            }
            return true;
        }

        // The pinned Shaded shader interpolates the unnormalized world
        // normal Y into floor/clamp shadow selection. A uniform-scale batch
        // changes raw Y by the source scale, while directional SH normals
        // retain their normalized direction. Admit only triangles entirely
        // inside the same constant shadow band in both representations.
        internal static bool ShadeBands(Renderer renderer, Mesh mesh, Matrix4x4 matrix, float scale, bool allowWind)
        {
            const float margin=.0002f;
            if(scale<=0||renderer.lightmapIndex>=0)return false;
            Vector3[] normals=mesh.normals;
            if(normals.Length!=mesh.vertexCount)return false;
            var raw=new float[normals.Length];
            for(int i=0;i<normals.Length;i++)
            {
                if(Mathf.Abs(normals[i].sqrMagnitude-1)>.0001f)return false;
                raw[i]=matrix.MultiplyVector(normals[i]).y;
            }
            Material[] materials=renderer.sharedMaterials;
            for(int sub=0;sub<materials.Length;sub++)
            {
                Material material=materials[sub];
                string shader=material.shader.name;
                bool wind=shader=="Wind/Diffuse";
                if(shader!="Custom/DiffuseSimpleLightingShaded"&&!wind)continue;
                if(wind&&!allowWind)return false;
                if((!wind&&!material.HasProperty("_ShadowAngle"))||!material.HasProperty("_ShadowStrength"))return false;
                float angle=wind ? .15f : material.GetFloat("_ShadowAngle"),strength=material.GetFloat("_ShadowStrength");
                float top=wind ? .15f : 0;
                if(angle<0||angle>1||strength<0||strength>1)return false;
                if(strength==1)continue;
                float dark=strength>=.75f?Mathf.Max(-angle,strength-1+top):-angle;
                int[] triangles=mesh.GetTriangles(sub);
                if(triangles.Length==0||triangles.Length%3!=0)return false;
                for(int t=0;t<triangles.Length;t+=3)
                {
                    float a=raw[triangles[t]],b=raw[triangles[t+1]],c=raw[triangles[t+2]];
                    float lo=Mathf.Min(a,Mathf.Min(b,c)),hi=Mathf.Max(a,Mathf.Max(b,c));
                    float bothLo=Mathf.Min(lo,lo/scale),bothHi=Mathf.Max(hi,hi/scale);
                    if(bothLo>=top+margin||bothHi<dark-margin)continue;
                    if(strength<.75f&&bothLo>-angle+margin&&bothHi<top-.25f-margin)continue;
                    if(lo==0&&hi==0&&angle>margin)continue;
                    return false;
                }
            }
            return true;
        }

        internal static Result Batch(Renderer[] renderers, int layer, string groupSelection, string shader)
        {
            return BatchSubset(renderers, layer, groupSelection, shader, false, null, null);
        }

        internal static bool Candidate(Renderer source, Dictionary<Mesh, bool> readable, out string group,
            out Mesh mesh, out bool wind)
        {
            group = null;
            mesh = null;
            wind = false;
            if (!source || !(source is MeshRenderer) || !source.enabled ||
                source.isPartOfStaticBatch || source.useLightProbes ||
                !ForestGeometry(source.transform, false) ||
                !Near(source.localToWorldMatrix, source.transform.localToWorldMatrix)) return false;
            Transform root = source.transform;
            while (root.parent && root.parent.name != "01_Geometry") root = root.parent;
            group = root.name;
            if (!Materials(source, out wind)) return false;
            MeshFilter filter = source.GetComponent(typeof(MeshFilter)) as MeshFilter;
            mesh = filter ? filter.sharedMesh : null;
            return mesh && mesh.vertexCount > 0 && source.sharedMaterials.Length == mesh.subMeshCount &&
                Readable(mesh, readable);
        }

        internal static Result BatchSubset(Renderer[] renderers, int layer, string groupSelection, string shader,
            bool allowWind, Predicate<Renderer> extra, GameObject batchRoot)
        {
            var result = new Result();
            if (!BatchLicense()) return result;
            var readable = new Dictionary<Mesh, bool>();
            var stockMeshes = new Dictionary<Mesh, bool>();
            var state = new Dictionary<GameObject, SourceState>();
            long prepare = Timeline.Now();
            var objects = new List<GameObject>();
            int vertices = 0;
            foreach (Renderer source in renderers)
            {
                if (!source || source.gameObject.layer != layer || (extra != null && !extra(source))) continue;
                Mesh mesh;
                string group;
                bool wind;
                if (!Candidate(source, readable, out group, out mesh, out wind) || (wind && !allowWind)) continue;
                if (groupSelection == "walls")
                {
                    if (group != "Walls" && group != "Cliffs" && group != "CaveRocks") continue;
                }
                else if (groupSelection != "all" && group != groupSelection) continue;
                if (shader != null && Array.Exists(source.sharedMaterials, delegate(Material m) {
                    return m.shader.name != shader;
                })) continue;
                if (vertices + mesh.vertexCount > 600000) continue;
                stockMeshes[mesh] = true;
                objects.Add(source.gameObject);
                MeshCollider collider = source.GetComponent(typeof(MeshCollider)) as MeshCollider;
                state.Add(source.gameObject, new SourceState { transform=source.transform.localToWorldMatrix,
                    materials=source.sharedMaterials, collider=collider, collisionMesh=collider ? collider.sharedMesh : null,
                    bounds=source.bounds });
                vertices += mesh.vertexCount;
            }
            result.eligible = objects.Count;
            result.vertices = vertices;
            result.prepare = Timeline.Now() - prepare;
            if (objects.Count < 2) return result;
            int affected = 0;
            var combined = new Dictionary<Mesh, bool>();
            long start = Timeline.Now();
            StaticBatchingUtility.Combine(objects.ToArray(), batchRoot);
            long elapsed = Timeline.Now() - start;
            foreach (GameObject item in objects)
            {
                MeshRenderer renderer = item.GetComponent(typeof(MeshRenderer)) as MeshRenderer;
                if (renderer.isPartOfStaticBatch) affected++;
                Mesh mesh = ((MeshFilter)item.GetComponent(typeof(MeshFilter))).sharedMesh;
                if (mesh && !stockMeshes.ContainsKey(mesh)) combined[mesh] = true;
                SourceState original = state[item];
                Material[] materials = renderer.sharedMaterials;
                MeshCollider collider = item.GetComponent(typeof(MeshCollider)) as MeshCollider;
                bool same = materials.Length == original.materials.Length;
                for (int i = 0; same && i < materials.Length; ++i) same = materials[i] == original.materials[i];
                if (!renderer.enabled || item.layer != layer ||
                    !Near(original.transform, item.transform.localToWorldMatrix) || !same ||
                    collider != original.collider || (collider && collider.sharedMesh != original.collisionMesh)) result.changed++;
                Bounds bounds = renderer.bounds;
                if ((bounds.center-original.bounds.center).sqrMagnitude > .0001f ||
                    (bounds.size-original.bounds.size).sqrMagnitude > .0001f) result.boundsChanged++;
                // Static batching can tighten an original rotated mesh's
                // conservative AABB. Keep this separate from object state.
                Vector3 low = original.bounds.min - bounds.min, high = bounds.max - original.bounds.max;
                float outside = Mathf.Max(Mathf.Max(low.x, low.y), Mathf.Max(low.z,
                    Mathf.Max(high.x, Mathf.Max(high.y, high.z))));
                if (outside > .01f) result.boundsOutside++;
                result.maxOutside = Mathf.Max(result.maxOutside, outside);
                result.maxCenterShift = Mathf.Max(result.maxCenterShift, (bounds.center-original.bounds.center).magnitude);
            }
            result.affected = affected;
            result.meshes = combined.Count;
            result.combine = elapsed;
            return result;
        }

        internal static Result BatchCompatible(Renderer[] renderers,int layer)
        {
            return BatchCompatible(renderers,layer,0);
        }

        private static string Cell(Renderer renderer,int size)
        {
            if(size==0)return "";
            Vector3 center=renderer.bounds.center;
            return ","+Mathf.FloorToInt(center.x/size)+","+Mathf.FloorToInt(center.z/size);
        }

        private static Result BatchCompatible(Renderer[] renderers,int layer,int cell)
        {
            var selected=new List<Renderer>();
            var readable=new Dictionary<Mesh,bool>();
            foreach(Renderer renderer in renderers)
            {
                if(!renderer||renderer.gameObject.layer!=layer)continue;
                Mesh mesh;string group;bool wind;
                if(Candidate(renderer,readable,out group,out mesh,out wind)&&Compatible(renderer,group))
                    selected.Add(renderer);
            }
            if(cell==0)return BatchSubset(selected.ToArray(),layer,"all",null,true,null,null);
            var groups=new Dictionary<string,List<Renderer>>();
            foreach(Renderer renderer in selected)
            {
                string key=Cell(renderer,cell);
                List<Renderer> list;
                if(!groups.TryGetValue(key,out list)){list=new List<Renderer>();groups.Add(key,list);}
                list.Add(renderer);
            }
            Result total=new Result();
            foreach(List<Renderer> list in groups.Values)
            {
                Result r=BatchSubset(list.ToArray(),layer,"all",null,true,null,null);
                total.eligible+=r.eligible;total.affected+=r.affected;total.meshes+=r.meshes;
                total.vertices+=r.vertices;total.changed+=r.changed;total.boundsOutside+=r.boundsOutside;
                total.prepare+=r.prepare;total.combine+=r.combine;
            }
            return total;
        }

        internal static GroupResult BatchScaleGroups(Renderer[] renderers,string category,int minimum)
        {
            return BatchScaleGroups(renderers,category,minimum,0);
        }

        private static GroupResult BatchScaleGroups(Renderer[] renderers,string category,int minimum,int cell)
        {
            var total=new GroupResult();
            var readable=new Dictionary<Mesh,bool>();
            var groups=new Dictionary<string,List<Renderer>>();
            foreach(Renderer renderer in renderers)
            {
                if(!renderer||(renderer.gameObject.layer!=0&&renderer.gameObject.layer!=10))continue;
                Mesh mesh;string group;bool wind;
                if(!Candidate(renderer,readable,out group,out mesh,out wind)||Wall(renderer,group)||
                    renderer.lightmapIndex>=0||!ArtCompatible(renderer,group,mesh)||Category(renderer.sharedMaterials)!=category)continue;
                float scale;bool rigid;
                if(!Uniform(renderer.localToWorldMatrix,out scale,out rigid)||rigid)continue;
                string key=renderer.gameObject.layer+","+Math.Round(scale,4).ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+Cell(renderer,cell);
                List<Renderer> list;
                if(!groups.TryGetValue(key,out list)){list=new List<Renderer>();groups.Add(key,list);}
                list.Add(renderer);
            }
            foreach(List<Renderer> list in groups.Values)
            {
                if(list.Count<minimum)continue;
                Renderer first=list[0];float scale;bool rigid;
                Uniform(first.localToWorldMatrix,out scale,out rigid);
                GameObject root=new GameObject("ShelterVR scale batch");
                root.transform.localScale=new Vector3(scale,scale,scale);
                Result r=BatchSubset(list.ToArray(),first.gameObject.layer,"all",null,true,null,root);
                total.eligible+=r.eligible;total.affected+=r.affected;total.vertices+=r.vertices;
                total.meshes+=r.meshes;total.changed+=r.changed;total.boundsOutside+=r.boundsOutside;
                total.prepare+=r.prepare;total.combine+=r.combine;
                if(r.affected==0)UnityObject.Destroy(root);
                else total.groups++;
            }
            return total;
        }

        // Experimental groups are confined to the frozen isolated study.
        internal static void ApplyVisibilityStudy(string variant)
        {
            if(Environment.GetEnvironmentVariable("SHELTERVR_OFFLINE")!="1")
                throw new InvalidOperationException("Private visibility test only");
            if(variant=="Toggle")
            {
                var readable=new Dictionary<Mesh,bool>();
                int count=0;
                foreach(UnityObject item in UnityObject.FindObjectsOfType(typeof(Renderer)))
                {
                    Renderer r=item as Renderer;
                    if(!r || (r.gameObject.layer!=0 && r.gameObject.layer!=10))continue;
                    Mesh mesh;string group;bool wind;
                    if(!Candidate(r,readable,out group,out mesh,out wind)||!Compatible(r,group))continue;
                    r.enabled=false;
                    r.enabled=true;
                    ++count;
                }
                Evidence.Write("visibility toggle-only affected={0}",count);
                return;
            }
            if(variant=="NoRefresh" || variant=="FullUnion")variant="Expanded";
            int cell=variant=="Grid32"?32:variant=="Grid64"?64:0;
            if(cell==0 && variant!="Expanded" && variant!="Walls" && variant!="Compatible" && variant!="Scale")
                throw new InvalidOperationException("Unknown visibility variant");
            Renderer[] renderers=Array.ConvertAll(UnityObject.FindObjectsOfType(typeof(Renderer)),
                delegate(UnityObject item){return item as Renderer;});
            if(variant!="Scale")
                foreach(int layer in new int[]{0,10})
                {
                    if(variant=="Walls" && layer==0)continue;
                    Result r=variant=="Walls"?Batch(renderers,layer,"walls",null):BatchCompatible(renderers,layer,cell);
                    Evidence.Write("visibility batch layer={0} eligible={1} affected={2} meshes={3} vertices={4} prepare={5} combine={6} changed={7} boundsOutside={8}",
                        layer,r.eligible,r.affected,r.meshes,r.vertices,r.prepare,r.combine,r.changed,r.boundsOutside);
                    if(r.changed!=0)throw new InvalidOperationException("Changed original renderer");
                }
            if(variant=="Walls" || variant=="Compatible")return;
            foreach(string category in new string[]{"shade","wind-shade"})
            {
                GroupResult r=BatchScaleGroups(renderers,category,4,cell);
                Evidence.Write("visibility scale category={0} groups={1} affected={2} meshes={3} vertices={4} prepare={5} combine={6} changed={7} boundsOutside={8}",
                    category,r.groups,r.affected,r.meshes,r.vertices,r.prepare,r.combine,r.changed,r.boundsOutside);
                if(r.changed!=0)throw new InvalidOperationException("Changed original renderer");
            }
        }

        internal static void ApplyForest()
        {
            if (Environment.GetEnvironmentVariable("SHELTERVR_G3_NO_WALL_BATCH") == "1")
            {
                Evidence.Write("forest batch development control disabled");
                return;
            }
            bool wallsOnly=Environment.GetEnvironmentVariable("SHELTERVR_G3_WALL_ONLY")=="1";
            UnityObject[] items = UnityObject.FindObjectsOfType(typeof(Renderer));
            Renderer[] renderers = Array.ConvertAll(items, delegate(UnityObject item) { return item as Renderer; });
            // Leave these sources to the hillside material groups. Ineligible
            // objects keep their original renderers, meshes and colliders.
            if(!wallsOnly && Application.loadedLevelName=="01_Forest" &&
               Environment.GetEnvironmentVariable("SHELTERVR_HILLSIDE")!="0"){
                for(int i=0;i<renderers.Length;i++){
                    MeshRenderer r=renderers[i] as MeshRenderer;
                    if(!r || !r.sharedMaterial)continue;
                    string m=r.sharedMaterial.name;
                    if(m=="GrassHigh01" || m=="undergrowth01Alpha" || m=="Rock01" || m=="RockSmall01" ||
                       m=="CavePinetree" || m=="CaveEarth" || m=="CaveRock" || m=="Grass01" ||
                       m=="AroniaLeafs01")renderers[i]=null;
                }
            }
            foreach(int layer in new int[]{0,10})
            {
                if(wallsOnly&&layer==0)continue;
                Result result=wallsOnly?Batch(renderers,layer,"walls",null):BatchCompatible(renderers,layer);
                Evidence.Write("forest batch wallOnly={0} layer={1} eligible={2} affected={3} vertices={4} meshes={5} prepareTicks={6} combineTicks={7} changed={8} boundsOutside={9}",
                    wallsOnly,layer,result.eligible,result.affected,result.vertices,result.meshes,result.prepare,result.combine,
                    result.changed,result.boundsOutside);
                if(result.changed!=0)throw new InvalidOperationException("Forest batch changed original renderer state");
            }
            if(wallsOnly)return;
            foreach(string category in new string[]{"shade","wind-shade"})
            {
                GroupResult result=BatchScaleGroups(renderers,category,4);
                Evidence.Write("forest scale batch category={0} groups={1} eligible={2} affected={3} vertices={4} meshes={5} prepareTicks={6} combineTicks={7} changed={8} boundsOutside={9}",
                    category,result.groups,result.eligible,result.affected,result.vertices,result.meshes,result.prepare,result.combine,
                    result.changed,result.boundsOutside);
                if(result.changed!=0)throw new InvalidOperationException("Forest scale batch changed original renderer state");
            }
        }
    }
}
