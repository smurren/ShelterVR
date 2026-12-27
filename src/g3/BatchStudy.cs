using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ShelterVR.G1B
{
    // Desktop-only comparison of shader/transform compatible original renderers.
    internal sealed class BatchStudy
    {
        private sealed class Item
        {
            internal Renderer renderer;
            internal Mesh mesh;
            internal Material[] materials;
            internal MeshCollider collider;
            internal Mesh collisionMesh;
            internal int layer;
            internal string group, category, path;
            internal Matrix4x4 matrix;
            internal Matrix4x4 batchMatrix;
            internal Bounds originalBounds;
            internal bool rigid;
            internal Vector3 scale;
            internal float determinant, orthogonality;
        }

        private struct Peak
        {
            internal int x, y, difference, count;
            internal Color32 before, after;
        }

        private readonly List<Item> items = new List<Item>();
        private readonly string directory;
        private readonly StreamWriter inventory;
        private readonly Camera camera;
        private readonly RenderTexture full;
        private readonly Texture2D image, pixel;
        private readonly MeshProof.View[] views;
        private readonly string study;
        private readonly List<Item> affected = new List<Item>();
        private StreamWriter attribution, vertices;
        private readonly Dictionary<int,bool> inspected = new Dictionary<int,bool>();
        private readonly List<Item> beforeVisible = new List<Item>();
        private static List<Item> continuation;

        private static readonly CultureInfo Format = CultureInfo.InvariantCulture;
        private static string Csv(string value) { return "\"" + (value ?? "").Replace("\"", "\"\"") + "\""; }
        private static string PathOf(Transform t)
        {
            string name = t.name;
            while (t.parent) { t = t.parent; name = t.name + "/" + name; }
            return name;
        }
        internal BatchStudy(Renderer[] renderers, string directory, StreamWriter inventory, Camera camera,
            RenderTexture full, Texture2D image, Texture2D pixel, MeshProof.View[] views, string study)
        {
            this.directory = directory; this.inventory = inventory; this.camera = camera;
            this.full = full; this.image = image; this.pixel = pixel; this.views = views; this.study = study;
            var readable = new Dictionary<Mesh, bool>();
            using (StreamWriter file = new StreamWriter(Path.Combine(directory, "study-renderers.csv")))
            {
                file.WriteLine("id,path,layer,group,category,rigid,mesh,vertices,materials,shaders,lightmap,scaleX,scaleY,scaleZ,det,orthogonality,x,y,z,colors,normals,tangents");
                foreach (Renderer renderer in renderers)
                {
                    if (!renderer || (renderer.gameObject.layer != 0 && renderer.gameObject.layer != 10)) continue;
                    string group; Mesh mesh; bool wind;
                    if (!ForestBatch.Candidate(renderer, readable, out group, out mesh, out wind)) continue;
                    Matrix4x4 matrix = renderer.localToWorldMatrix;
                    Vector3 x = matrix.MultiplyVector(Vector3.right), y = matrix.MultiplyVector(Vector3.up),
                        z = matrix.MultiplyVector(Vector3.forward);
                    Vector3 scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
                    float determinant = Vector3.Dot(Vector3.Cross(x,y),z);
                    float ortho = Mathf.Max(Mathf.Abs(Vector3.Dot(x.normalized,y.normalized)),
                        Mathf.Max(Mathf.Abs(Vector3.Dot(x.normalized,z.normalized)),Mathf.Abs(Vector3.Dot(y.normalized,z.normalized))));
                    bool rigid = determinant > 0 && ortho < .0001f && Mathf.Abs(scale.x-1) < .0001f &&
                        Mathf.Abs(scale.y-1) < .0001f && Mathf.Abs(scale.z-1) < .0001f;
                    Material[] mats = renderer.sharedMaterials;
                    MeshCollider collider=renderer.GetComponent(typeof(MeshCollider)) as MeshCollider;
                    var names = new List<string>(); var shaders = new List<string>();
                    foreach (Material material in mats) { names.Add(material.name); shaders.Add(material.shader.name); }
                    Item item = new Item { renderer=renderer, mesh=mesh, materials=mats, collider=collider,
                        collisionMesh=collider?collider.sharedMesh:null,layer=renderer.gameObject.layer,group=group, category=ForestBatch.Category(mats),
                        path=PathOf(renderer.transform), matrix=matrix, scale=scale, determinant=determinant,
                        orthogonality=ortho, rigid=rigid, originalBounds=renderer.bounds };
                    items.Add(item);
                    Vector3 pos = renderer.transform.position;
                    file.WriteLine(String.Format(Format, "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11:R},{12:R},{13:R},{14:R},{15:R},{16:R},{17:R},{18:R},{19},{20},{21}",
                        renderer.GetInstanceID(),Csv(item.path),renderer.gameObject.layer,group,item.category,rigid,Csv(mesh.name),
                        mesh.vertexCount,Csv(String.Join("|",names.ToArray())),Csv(String.Join("|",shaders.ToArray())),
                        renderer.lightmapIndex,scale.x,scale.y,scale.z,determinant,ortho,pos.x,pos.y,pos.z,
                        mesh.colors32.Length,mesh.normals.Length,mesh.tangents.Length));
                }
            }
        }

        private bool Apply(string name, Predicate<Item> select)
        {
            affected.Clear();
            if ((study=="Groups"||study=="Unshadowed"||study=="Rock") && name=="shade-scaled")
            {
                beforeVisible.Clear();
                foreach(Item item in items)if(!item.renderer.isPartOfStaticBatch&&select(item))affected.Add(item);
                ProbeKnown("before-shade-scaled",3551,1,3931,1696);
                affected.Clear();
            }
            bool any = false;
            foreach (int layer in new int[]{0,10})
            {
                var selected = new List<Renderer>();
                foreach (Item item in items)
                    if (item.renderer.gameObject.layer == layer && !item.renderer.isPartOfStaticBatch && select(item))
                        selected.Add(item.renderer);
                ForestBatch.Result result = name=="safe" ? ForestBatch.BatchCompatible(selected.ToArray(),layer) :
                    ForestBatch.BatchSubset(selected.ToArray(),layer,"all",null,true,null,null);
                inventory.WriteLine("study,{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}",name,layer,
                    result.eligible,result.affected,result.vertices,result.meshes,result.prepare,result.combine,
                    result.changed,result.boundsOutside);
                if (result.changed != 0) throw new InvalidOperationException("Study changed renderer state");
                any |= result.affected > 0;
                foreach (Item item in items)
                    if (item.renderer.gameObject.layer == layer && selected.Contains(item.renderer) && item.renderer.isPartOfStaticBatch)
                    { item.batchMatrix=Matrix4x4.identity;affected.Add(item); }
            }
            if(name=="shade-scaled")
            {
                foreach(Item item in beforeVisible)
                    if(item.renderer.isPartOfStaticBatch&&!inspected.ContainsKey(item.renderer.GetInstanceID()))
                    {inspected.Add(item.renderer.GetInstanceID(),true);InspectVertices("before-visible-after-batch",item);}
                if(beforeVisible.Count>0)ProbeWider();
            }
            return any;
        }

        private bool ApplyScaleRoots(string category)
        {
            affected.Clear();
            var unbatched=new List<Item>();
            var renderers=new List<Renderer>();
            foreach(Item item in items)
                if(!item.renderer.isPartOfStaticBatch){unbatched.Add(item);renderers.Add(item.renderer);}
            ForestBatch.GroupResult result=ForestBatch.BatchScaleGroups(renderers.ToArray(),category,
                study=="Roots"?2:4);
            inventory.WriteLine("scale-roots,{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}",category,result.groups,
                result.eligible,result.affected,result.vertices,result.meshes,result.prepare,result.combine,
                result.changed,result.boundsOutside);
            foreach(Item item in unbatched)
                if(item.renderer.isPartOfStaticBatch){item.batchMatrix=item.renderer.localToWorldMatrix;affected.Add(item);}
            if(result.changed!=0)throw new InvalidOperationException("Scale root changed original renderer state");
            return result.affected>0;
        }

        private static int Difference(Color32 a, Color32 b)
        {
            return Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
        }

        private static void ReadRow(Stream stream, byte[] row)
        {
            int count = 0;
            while (count < row.Length) {
                int n = stream.Read(row,count,row.Length-count);
                if (n == 0) throw new EndOfStreamException("Pixel control");
                count += n;
            }
        }

        private static Color32 ColorAt(byte[] row,int x)
        {
            return new Color32(row[x*3],row[x*3+1],row[x*3+2],255);
        }

        private static void Summarize(StreamWriter file, string mode, MeshProof.View view, string relation,
            int total, int exact, int above4, int above16, int maximum, long sum)
        {
            file.WriteLine(String.Format(Format,"{0},{1},{2},{3},{4},{5},{6},{7},{8},{9:R}",mode,
                view.frame,view.eye,relation,total,exact,above4,above16,maximum,sum/(3.0*total)));
        }

        // Exact native-resolution RGB comparison. A row-streamed stock and
        // preceding-state reference keeps the 32-bit player bounded.
        private void Capture(string mode, StreamWriter stats, StreamWriter spatial, StreamWriter peaks, bool allViews)
        {
            int width = full.width, height = full.height, total = width*height;
            const int grid = 16;
            foreach (MeshProof.View view in views)
            {
                if (!allViews && view.frame != 3551) continue;
                MeshProof.Draw(camera, view, full);
                RenderTexture.active = full;
                image.ReadPixels(new Rect(0,0,width,height),0,0,false);
                Color32[] pixels = image.GetPixels32();
                string stem = view.frame+"-"+view.eye;
                string baseline = Path.Combine(directory,"study-stock-"+stem+".rgb");
                string previous = Path.Combine(directory,"study-last-"+stem+".rgb");
                byte[] row = new byte[width*3], prior = new byte[width*3], control = new byte[width*3];
                var tiles = new Peak[grid*grid];
                int exact=0, above4=0, above16=0, max=0, pExact=0,pAbove4=0,pAbove16=0,pMax=0;
                long sum=0, pSum=0;
                bool first = mode == "stock";
                using (FileStream stock = new FileStream(baseline,first?FileMode.CreateNew:FileMode.Open,
                    first?FileAccess.Write:FileAccess.Read))
                using (FileStream last = new FileStream(previous,first?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite))
                {
                    for (int y=0;y<height;y++)
                    {
                        if (!first) { ReadRow(stock,control); ReadRow(last,prior); }
                        for (int x=0;x<width;x++)
                        {
                            Color32 color=pixels[y*width+x];
                            int at=x*3;
                            row[at]=color.r;row[at+1]=color.g;row[at+2]=color.b;
                            if (first) continue;
                            Color32 a=ColorAt(control,x), b=ColorAt(prior,x);
                            int d=Difference(a,color), p=Difference(b,color);
                            sum+=Math.Abs(a.r-color.r)+Math.Abs(a.g-color.g)+Math.Abs(a.b-color.b);
                            pSum+=Math.Abs(b.r-color.r)+Math.Abs(b.g-color.g)+Math.Abs(b.b-color.b);
                            if(d==0)exact++;
                            if(d>4)above4++;
                            if(d>16)above16++;
                            max=Math.Max(max,d);
                            if(p==0)pExact++;
                            if(p>4)pAbove4++;
                            if(p>16)pAbove16++;
                            pMax=Math.Max(pMax,p);
                            if(p>4)
                            {
                                int index=(y*grid/height)*grid+x*grid/width;
                                Peak t=tiles[index];t.count++;
                                if(p>t.difference){t.x=x;t.y=y;t.difference=p;t.before=b;t.after=color;}
                                tiles[index]=t;
                            }
                        }
                        if(first)stock.Write(row,0,row.Length);
                        else last.Position-=row.Length;
                        last.Write(row,0,row.Length);
                    }
                }
                if(first){exact=total;pExact=total;}
                Summarize(stats,mode,view,"stock",total,exact,above4,above16,max,sum);
                Summarize(stats,mode,view,"prior",total,pExact,pAbove4,pAbove16,pMax,pSum);
                for(int i=0;i<tiles.Length;i++)if(tiles[i].count>0)
                    spatial.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7}",mode,view.frame,view.eye,i,
                        tiles[i].count,tiles[i].difference,tiles[i].x,tiles[i].y);
                // Attribute significant changes to individual actual batched
                // renderers by temporarily suppressing one renderer at a
                // time, using the precise native pixel and matching view.
                if(affected.Count>0 && pAbove16>0 &&
                    ((study!="Verify"&&study!="VerifyExpanded")||pAbove16>=200))
                {
                    Array.Sort(tiles,delegate(Peak a,Peak b){return b.count.CompareTo(a.count);});
                    for(int i=0;i<Math.Min(3,tiles.Length);i++)
                        if(tiles[i].difference>16) Attribute(mode,view,tiles[i],peaks);
                }
            }
        }

        private void Attribute(string mode, MeshProof.View view, Peak peak, StreamWriter log)
        {
            Ray ray = camera.ViewportPointToRay(new Vector3((peak.x+.5f)/full.width,(peak.y+.5f)/full.height,0));
            var nearby = new List<KeyValuePair<float,Item>>();
            foreach(Item item in affected)
            {
                Bounds bounds=item.originalBounds;
                bounds.Expand(3);
                float distance;
                if(bounds.IntersectRay(ray,out distance))nearby.Add(new KeyValuePair<float,Item>(distance,item));
            }
            nearby.Sort(delegate(KeyValuePair<float,Item> a,KeyValuePair<float,Item> b){return a.Key.CompareTo(b.Key);});
            int tested=0;
            foreach(KeyValuePair<float,Item> candidate in nearby)
            {
                if(tested++>=16)break;
                Renderer renderer=candidate.Value.renderer;
                renderer.enabled=false;
                Color32 hidden;
                try {
                    MeshProof.Draw(camera,view,full);RenderTexture.active=full;
                    pixel.ReadPixels(new Rect(peak.x,peak.y,1,1),0,0,false);
                    hidden=pixel.GetPixels32()[0];
                }finally{renderer.enabled=true;}
                int effect=Difference(hidden,peak.after);
                if(effect>4) {
                    log.WriteLine(String.Format(Format,"{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15}",
                        mode,view.frame,view.eye,peak.x,peak.y,peak.count,peak.difference,renderer.GetInstanceID(),
                        Csv(candidate.Value.path),Csv(candidate.Value.mesh.name),peak.before.r+" "+peak.before.g+" "+peak.before.b,
                        peak.after.r+" "+peak.after.g+" "+peak.after.b,hidden.r+" "+hidden.g+" "+hidden.b,
                        effect,Difference(hidden,peak.before),candidate.Key));
                    if(renderer.isPartOfStaticBatch&&!inspected.ContainsKey(renderer.GetInstanceID()))
                    {
                        inspected.Add(renderer.GetInstanceID(),true);
                        InspectVertices(mode,candidate.Value);
                    }
                    else if(mode.StartsWith("before-")&&!beforeVisible.Contains(candidate.Value))beforeVisible.Add(candidate.Value);
                }
            }
            // Restore the full image after the individual suppressions.
            MeshProof.Draw(camera,view,full);
        }

        private void ProbeKnown(string mode,int frame,int eye,int x,int y)
        {
            foreach(MeshProof.View view in views)
            {
                if(view.frame!=frame||view.eye!=eye)continue;
                MeshProof.Draw(camera,view,full);RenderTexture.active=full;
                pixel.ReadPixels(new Rect(x,y,1,1),0,0,false);
                Color32 color=pixel.GetPixels32()[0];
                Attribute(mode,view,new Peak{x=x,y=y,before=color,after=color},attribution);
            }
        }

        private void ProbeWider()
        {
            foreach(MeshProof.View original in views)
            {
                if(original.frame!=3551||original.eye!=1)continue;
                MeshProof.View wider=original;
                wider.projection.m00*=.95f;wider.projection.m11*=.95f;
                wider.projection.m02*=.95f;wider.projection.m12*=.95f;
                int x=(int)((3931+.5f-full.width*.5f)*.95f+full.width*.5f);
                int y=(int)((1696+.5f-full.height*.5f)*.95f+full.height*.5f);
                var current=new List<Item>(affected);
                affected.Clear();affected.AddRange(beforeVisible);
                MeshProof.Draw(camera,wider,full);RenderTexture.active=full;
                Color32 color=ReadOne(x,y);
                Attribute("wider-after-shade-scaled",wider,new Peak{x=x,y=y,before=color,after=color},attribution);
                affected.Clear();affected.AddRange(current);
            }
        }

        private Color32 ReadOne(int x,int y)
        {
            pixel.ReadPixels(new Rect(x,y,1,1),0,0,false);
            return pixel.GetPixels32()[0];
        }

        private void InspectVertices(string mode, Item item)
        {
            Mesh actual=((MeshFilter)item.renderer.GetComponent(typeof(MeshFilter))).sharedMesh;
            Vector3[] op=item.mesh.vertices, ap=actual.vertices, on=item.mesh.normals, an=actual.normals;
            Color32[] oc=item.mesh.colors32, ac=actual.colors32;
            Vector2[] ou=item.mesh.uv, au=actual.uv;
            Vector4[] ot=item.mesh.tangents, at=actual.tangents;
            Matrix4x4 combined=item.batchMatrix;
            int offset=-1, matching=0;
            // Unity emits source vertices contiguously in this implementation.
            // Require the entire transformed vertex span to agree before using
            // it to attribute normals or vertex attributes. Report refusal.
            for(int i=0;i+op.Length<=ap.Length&&offset<0;i++)
            {
                if((combined.MultiplyPoint3x4(ap[i])-item.matrix.MultiplyPoint3x4(op[0])).sqrMagnitude>.000001f)continue;
                int matches=0;
                while(matches<op.Length &&
                    (combined.MultiplyPoint3x4(ap[i+matches])-item.matrix.MultiplyPoint3x4(op[matches])).sqrMagnitude<=.000001f)
                    matches++;
                matching=Math.Max(matching,matches);
                if(matches==op.Length)offset=i;
            }
            if(offset<0)
            {
                vertices.WriteLine("{0},{1},{2},unmapped,{3},{4},{5}",mode,item.renderer.GetInstanceID(),
                    Csv(item.path),op.Length,ap.Length,matching);
                return;
            }
            float maxRaw=0,maxDirection=0,maxPosition=0,maxUV=0,maxTangent=0;int colors=0,tangentW=0;
            for(int i=0;i<op.Length;i++)
            {
                maxPosition=Mathf.Max(maxPosition,(item.matrix.MultiplyPoint3x4(op[i])-combined.MultiplyPoint3x4(ap[i+offset])).magnitude);
                if(on.Length==op.Length && an.Length==ap.Length)
                {
                    Vector3 before=item.matrix.MultiplyVector(on[i]), after=combined.MultiplyVector(an[i+offset]);
                    maxRaw=Mathf.Max(maxRaw,Mathf.Abs(before.y-after.y));
                    maxDirection=Mathf.Max(maxDirection,(before.normalized-after.normalized).magnitude);
                }
                if(oc.Length==op.Length && ac.Length==ap.Length &&
                    (Difference(oc[i],ac[i+offset])!=0||oc[i].a!=ac[i+offset].a))colors++;
                if(ou.Length==op.Length && au.Length==ap.Length)
                    maxUV=Mathf.Max(maxUV,(ou[i]-au[i+offset]).magnitude);
                if(ot.Length==op.Length&&at.Length==ap.Length)
                {
                    Vector4 a=ot[i], b=at[i+offset];
                    Vector3 ta=item.matrix.MultiplyVector(new Vector3(a.x,a.y,a.z));
                    Vector3 tb=combined.MultiplyVector(new Vector3(b.x,b.y,b.z));
                    maxTangent=Mathf.Max(maxTangent,(ta.normalized-tb.normalized).magnitude);
                    if(a.w!=b.w)tangentW++;
                }
            }
            vertices.WriteLine(String.Format(Format,"{0},{1},{2},mapped,{3},{4},{5},{6:R},{7:R},{8:R},{9},{10:R},{11:R},{12},{13}",
                mode,item.renderer.GetInstanceID(),Csv(item.path),op.Length,ap.Length,offset,maxPosition,maxRaw,maxDirection,
                colors,maxUV,maxTangent,tangentW,ForestBatch.Near(item.renderer.localToWorldMatrix,combined)));
            if(mode=="isolated-rock")InspectIndices(item,actual,offset);
        }

        private static string TriangleKey(int a,int b,int c)
        {
            if(b<=a&&b<=c)return b+","+c+","+a;
            if(c<=a&&c<=b)return c+","+a+","+b;
            return a+","+b+","+c;
        }

        private void InspectIndices(Item item,Mesh combined,int offset)
        {
            var expected=new Dictionary<string,int>();
            int source=0,matched=0,reversed=0,unexpected=0;
            for(int sub=0;sub<item.mesh.subMeshCount;sub++)
            {
                int[] indices=item.mesh.GetTriangles(sub);
                for(int t=0;t<indices.Length;t+=3)
                {
                    string key=TriangleKey(indices[t],indices[t+1],indices[t+2]);
                    int n;expected.TryGetValue(key,out n);expected[key]=n+1;source++;
                }
            }
            var subsets=new List<string>();
            for(int sub=0;sub<combined.subMeshCount;sub++)
            {
                int[] indices=combined.GetTriangles(sub);
                int own=0;
                for(int t=0;t<indices.Length;t+=3)
                {
                    int a=indices[t]-offset,b=indices[t+1]-offset,c=indices[t+2]-offset;
                    if(a<0||b<0||c<0||a>=item.mesh.vertexCount||b>=item.mesh.vertexCount||c>=item.mesh.vertexCount)continue;
                    own++;
                    string key=TriangleKey(a,b,c);int n;
                    if(expected.TryGetValue(key,out n)&&n>0){matched++;expected[key]=n-1;}
                    else
                    {
                        key=TriangleKey(a,c,b);
                        if(expected.TryGetValue(key,out n)&&n>0){reversed++;expected[key]=n-1;}
                        else unexpected++;
                    }
                }
                if(own>0)subsets.Add(sub+":"+own);
            }
            var property=typeof(Renderer).GetProperty("staticBatchIndex",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
            inventory.WriteLine("rock-indices,{0},{1},{2},{3},{4},{5},{6},{7},{8}",item.renderer.GetInstanceID(),
                source,matched,reversed,unexpected,source-matched-reversed,
                property==null?"unknown":property.GetValue(item.renderer,null),String.Join("|",subsets.ToArray()),
                Csv(item.renderer.transform.lossyScale.ToString()));
        }

        private static bool Wall(Item item)
        {
            return item.renderer.gameObject.layer==10 &&
                (item.group=="Walls" || item.group=="Cliffs" || item.group=="CaveRocks");
        }

        private static bool Safe(Item item)
        {
            return ForestBatch.Compatible(item.renderer,item.group);
        }

        private static bool Uniform(Item item)
        {
            return item.determinant>0&&item.orthogonality<.0001f&&
                Mathf.Abs(item.scale.x-item.scale.y)<.0001f&&Mathf.Abs(item.scale.x-item.scale.z)<.0001f;
        }

        private static bool BandSafe(Item item)
        {
            if(item.category!="shade"||item.rigid||!Uniform(item))return false;
            float scale=(item.scale.x+item.scale.y+item.scale.z)/3;
            return ForestBatch.ShadeBands(item.renderer,item.mesh,item.matrix,scale,false);
        }

        private static bool WindBandSafe(Item item)
        {
            if(item.category!="wind-shade"||item.rigid||!Uniform(item))return false;
            float scale=(item.scale.x+item.scale.y+item.scale.z)/3;
            return ForestBatch.ShadeBands(item.renderer,item.mesh,item.matrix,scale,true);
        }

        // Isolate the exact nonuniform rock identified by the stock-side
        // suppression probe. Keep the same complete native viewport and
        // optics, and restore every renderer/camera setting immediately.
        private void RockOnly(Item target, Color32[][] control, StreamWriter log, bool before)
        {
            var hidden=new List<Renderer>();
            int mask=camera.cullingMask;
            CameraClearFlags clear=camera.clearFlags;
            Color background=camera.backgroundColor;
            try
            {
                foreach(UnityEngine.Object item in UnityEngine.Object.FindObjectsOfType(typeof(Renderer)))
                {
                    Renderer renderer=item as Renderer;
                    if(renderer&&renderer!=target.renderer&&renderer.enabled&&renderer.gameObject.layer==10)
                    {renderer.enabled=false;hidden.Add(renderer);}
                }
                camera.cullingMask=1<<10;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(1,0,1,1);
                foreach(MeshProof.View view in views)
                {
                    if(view.frame!=3551)continue;
                    MeshProof.Draw(camera,view,full);RenderTexture.active=full;
                    image.ReadPixels(new Rect(0,0,full.width,full.height),0,0,false);
                    Color32[] colors=image.GetPixels32();
                    if(before)control[view.eye]=colors;
                    int coverage=0,baselineCoverage=0,maskDifference=0;
                    for(int i=0;i<colors.Length;i++)
                    {
                        bool visible=colors[i].r!=255||colors[i].g!=0||colors[i].b!=255;
                        Color32 original=control[view.eye][i];
                        bool wasVisible=original.r!=255||original.g!=0||original.b!=255;
                        if(visible)coverage++;
                        if(wasVisible)baselineCoverage++;
                        if(visible!=wasVisible)maskDifference++;
                    }
                    log.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7}",before?"stock":"batch",view.eye,
                        target.renderer.GetInstanceID(),coverage,baselineCoverage,maskDifference,
                        Csv(target.originalBounds.ToString()),Csv(target.renderer.bounds.ToString()));
                    MeshProof.ComparePixels(inventory,before?"rock-alone-stock":"rock-alone-batch",view,control[view.eye],colors);
                }
            }
            finally
            {
                camera.cullingMask=mask;camera.clearFlags=clear;camera.backgroundColor=background;
                foreach(Renderer renderer in hidden)if(renderer)renderer.enabled=true;
            }
        }

        internal void Run(Action<string> measure)
        {
            bool allViews=study=="Verify"||study=="VerifyExpanded";
            var strengths=new Dictionary<Material,float>();
            try
            {
                if(study=="Unshadowed")
                {
                    using(StreamWriter materialLog=new StreamWriter(Path.Combine(directory,"study-materials.csv")))
                    {
                        materialLog.WriteLine("id,material,shader,strength,angle,vertexMod");
                        foreach(Item item in items)foreach(Material material in item.renderer.sharedMaterials)
                        {
                            if(!material.HasProperty("_ShadowStrength")||strengths.ContainsKey(material))continue;
                            float strength=material.GetFloat("_ShadowStrength");
                            strengths.Add(material,strength);
                            materialLog.WriteLine(String.Format(Format,"{0},{1},{2},{3:R},{4:R},{5:R}",material.GetInstanceID(),
                                Csv(material.name),Csv(material.shader.name),strength,
                                material.HasProperty("_ShadowAngle")?material.GetFloat("_ShadowAngle"):-1,
                                material.HasProperty("_VertexMod")?material.GetFloat("_VertexMod"):-1));
                            material.SetFloat("_ShadowStrength",1);
                        }
                    }
                }
                RunStages(measure,allViews);
                if(allViews)
                {
                    continuation=new List<Item>();
                    foreach(Item item in items)if(item.renderer.isPartOfStaticBatch)continuation.Add(item);
                }
            }
            finally { foreach(var property in strengths)if(property.Key)property.Key.SetFloat("_ShadowStrength",property.Value); }
        }

        internal static bool VerifyContinuation()
        {
            if(continuation==null)return false;
            int changed=0;
            foreach(Item item in continuation)
            {
                Renderer renderer=item.renderer;
                if(!renderer||!renderer.enabled||!renderer.isPartOfStaticBatch||renderer.gameObject.layer!=item.layer||
                    !ForestBatch.Near(item.matrix,renderer.transform.localToWorldMatrix)){changed++;continue;}
                Material[] materials=renderer.sharedMaterials;
                bool same=materials.Length==item.materials.Length;
                for(int i=0;same&&i<materials.Length;i++)same=materials[i]==item.materials[i];
                MeshCollider collider=renderer.GetComponent(typeof(MeshCollider)) as MeshCollider;
                if(!same||collider!=item.collider||(collider&&collider.sharedMesh!=item.collisionMesh))changed++;
            }
            Evidence.Write("study ordinary batched renderers={0} changed={1}",continuation.Count,changed);
            continuation=null;
            return changed==0;
        }

        private void RunStages(Action<string> measure,bool allViews)
        {
            using(StreamWriter stats=new StreamWriter(Path.Combine(directory,"study-full.csv")))
            using(StreamWriter spatial=new StreamWriter(Path.Combine(directory,"study-spatial.csv")))
            using(StreamWriter peaks=new StreamWriter(Path.Combine(directory,"study-attribution.csv")))
            using(StreamWriter vertexLog=new StreamWriter(Path.Combine(directory,"study-vertices.csv")))
            {
                attribution=peaks;vertices=vertexLog;
                stats.WriteLine("mode,source,eye,relation,total,exact,above4,above16,max,meanRGB");
                spatial.WriteLine("mode,source,eye,tile,above4,max,x,y");
                peaks.WriteLine("mode,source,eye,x,y,tileAbove4,max,id,path,mesh,before,after,hidden,effect,hiddenVsBefore,distance");
                vertexLog.WriteLine("mode,id,path,mapping,sourceVertices,combinedVertices,offsetOrMatches,maxPosition,maxRawNormalY,maxNormalDirection,colorChanges,maxUV,maxTangentDirection,tangentWChanges,rendererMatrixMatchesRoot");
                Action<string> sample=delegate(string mode){measure(mode);Capture(mode,stats,spatial,peaks,allViews);};
                sample("stock");sample("stock-repeat");
                if(study!="Groups")
                {
                    if(Apply("safe",Safe))sample("safe");
                    if(study=="Rock")
                    {
                        var targets=items.FindAll(delegate(Item item){
                            return item.group=="Rocks"&&item.category=="shade"&&!Uniform(item);});
                        if(targets.Count!=1)throw new InvalidOperationException("Expected the one nonuniform shaded rock");
                        Item target=targets[0];
                        var control=new Color32[2][];
                        using(StreamWriter rock=new StreamWriter(Path.Combine(directory,"study-rock.csv")))
                        {
                            rock.WriteLine("mode,eye,id,coverage,stockCoverage,maskDifference,stockBounds,currentBounds");
                            RockOnly(target,control,rock,true);
                            if(Apply("shade-scaled",delegate(Item item){return !Safe(item)&&item.category=="shade";}))
                                sample("shade-scaled");
                            InspectVertices("isolated-rock",target);
                            RockOnly(target,control,rock,false);
                        }
                    }
                    if(study=="Bands" && Apply("shade-bands",BandSafe))sample("shade-bands");
                    if(study=="WindBands" && Apply("wind-bands",WindBandSafe))sample("wind-bands");
                    if(study=="Roots"||study=="LargeRoots"||study=="VerifyExpanded")
                    {
                        if(ApplyScaleRoots("shade"))sample("shade-roots");
                        if(ApplyScaleRoots("wind-shade"))sample("wind-roots");
                    }
                    if(study=="Unshadowed")
                    {
                        if(Apply("shade-scaled",delegate(Item item){return !Safe(item)&&item.category=="shade";}))sample("shade-scaled");
                        if(Apply("wind-shade-scaled",delegate(Item item){return !Safe(item)&&item.category=="wind-shade";}))sample("wind-shade-scaled");
                    }
                    affected.Clear();sample("repeat");
                    return;
                }
                if(Apply("walls",Wall))sample("walls");
                string[] categories={"plain","shade","wind-cut","wind-shade"};
                foreach(bool rigid in new bool[]{true,false})
                    foreach(string category in categories)
                    {
                        string name=category+(rigid?"-rigid":"-scaled");
                        if(Apply(name,delegate(Item item){return !Wall(item)&&item.category==category&&item.rigid==rigid;}))
                            sample(name);
                    }
                affected.Clear();sample("repeat");
            }
        }
    }
}
