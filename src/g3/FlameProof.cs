using System;
using System.IO;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Isolated pixel trial only. Render a copy of one original mesh at its
    // real scene position. No copied scripts, colliders or particle simulation.
    internal static class FlameProof
    {
        static bool first;
        static int sampleFrame;
        static Matrix4x4 reference;
        static Vector3 anchor;
        static Quaternion rot;
        static GameObject subject;
        static Camera cam;
        static Texture2D cpu;
        static RenderTexture rt;
        static BinaryWriter output;
        static RenderTexture saved;
        static Renderer display;
        static Material original, corrected;
        static int slot;
        const int Count=18;
        const int N=640;

        static void Take(float yaw,float pitch,float side,float shift,float lift)
        {
            cam.transform.rotation=rot*Quaternion.Euler(pitch,yaw,0);
            cam.transform.position=anchor+rot*(Vector3.right*side+Vector3.up*lift);
            cam.ResetWorldToCameraMatrix();
            var p=reference;p.m02=shift;cam.projectionMatrix=p;
            // Changing the program between passes also matches the actual
            // multi-material scene. Restore the engine target before drawing.
            for(int pass=0;pass<2;pass++){
                display.sharedMaterial=pass==0?original:corrected;
                RenderTexture.active=saved;
                cam.Render();
                RenderTexture.active=rt;
                cpu.ReadPixels(new Rect(0,0,N,N),0,0,false);
                Color32[] pixels=cpu.GetPixels32();
                byte[] data=new byte[pixels.Length*3];
                for(int i=0;i<pixels.Length;i++){
                    data[i*3]=pixels[i].r;data[i*3+1]=pixels[i].g;data[i*3+2]=pixels[i].b;
                }
                output.BaseStream.Position=(slot+Count*pass)*N*N*3;
                output.Write(data);
                RenderTexture.active=saved;
            }
            ++slot;
        }
        static void Take(float yaw,float pitch,float side,float shift)
        {
            Take(yaw,pitch,side,shift,0);
        }
        // Record the actual triangles for nearest-surface reprojection. Use
        // camera-relative space for the numerical ray test, not UV generation.
        static void Geometry(string run,int sample,Mesh mesh)
        {
            Vector3[] points=mesh.vertices;
            int[] tri=mesh.triangles;
            Matrix4x4 m=subject.transform.localToWorldMatrix;
            using(BinaryWriter w=new BinaryWriter(File.Create(Path.Combine(run,"surface-"+sample+".bin")))){
                w.Write(points.Length);w.Write(tri.Length);
                foreach(Vector3 p in points){
                    Vector3 v=Quaternion.Inverse(rot)*(m.MultiplyPoint3x4(p)-anchor);
                    w.Write(v.x);w.Write(v.y);w.Write(v.z);
                }
                foreach(int t in tri)w.Write(t);
            }
            Evidence.Write("fire triangles source={0} id={1} vertices={2} indices={3}",subject.name,mesh.GetInstanceID(),points.Length,tri.Length);
        }
        internal static void Test(string run,int sample)
        {
            if(!FireSurface.Template || !FireSurface.Example)throw new InvalidOperationException("No qualified fire surface");
            Material mat=FireSurface.Surface;
            Shader fixedShader=FireSurface.Template.shader;
            Renderer source=sample==10301?FireSurface.Second:FireSurface.Example;
            if(sample==10301 && (!source || source.bounds.extents.sqrMagnitude<.1f)){
                foreach(Renderer other in Object.FindObjectsOfType(typeof(MeshRenderer))){
                    if(other!=FireSurface.Example && other.enabled && other.sharedMaterial==mat && other.bounds.extents.sqrMagnitude>.1f){
                        source=other;break;
                    }
                }
            }
            Vector4 worldU=mat.GetVector("_AnchorU"),worldV=mat.GetVector("_AnchorV");
            if(!source || source.bounds.extents.sqrMagnitude<.01f || worldU.x==0 || worldV.y==0)throw new InvalidOperationException("Missing world rows");
            if(!first){
                first=true;sampleFrame=Time.frameCount;
                Evidence.Write("fire proof object={0} enabled={1} shared={2} texture={3} scale={4} center={5} bounds={6}",source.name,source.enabled,mat.name,mat.mainTexture.name,mat.GetFloat("_Scale"),source.bounds.center,source.bounds.size);
            }
            saved=RenderTexture.active;slot=0;
            float clock=Time.time, before=mat.GetFloat("_OffsetY");
            Material stock=new Material(mat);
            stock.shader=FireSurface.Original;
            try{
                subject=new GameObject("Private flame sample");
                subject.name=source.name;subject.layer=31;
                subject.transform.parent=source.transform.parent;
                subject.transform.localPosition=source.transform.localPosition;
                subject.transform.localRotation=source.transform.localRotation;
                subject.transform.localScale=source.transform.localScale;
                ((MeshFilter)subject.AddComponent(typeof(MeshFilter))).sharedMesh=source.GetComponent<MeshFilter>().sharedMesh;
                display=(MeshRenderer)subject.AddComponent(typeof(MeshRenderer));
                original=stock;corrected=mat;
                cam=(Camera)new GameObject("Private flame camera").AddComponent(typeof(Camera));
                cam.enabled=false;cam.cullingMask=1<<31;cam.useOcclusionCulling=false;
                cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.black;
                rt=new RenderTexture(N,N,24);rt.Create();cam.targetTexture=rt;
                cpu=new Texture2D(N,N,TextureFormat.RGB24,false);
                reference=Matrix4x4.Perspective(70,1,.05f,300);
                rot=Quaternion.Euler(0,38,0);
                float distance=source.bounds.extents.magnitude*1.6f;
                anchor=source.bounds.center-rot*Vector3.forward*distance;
                cam.transform.position=anchor;cam.transform.rotation=rot;
                Geometry(run,sample,subject.GetComponent<MeshFilter>().sharedMesh);
                using(output=new BinaryWriter(File.Create(Path.Combine(run,"flame-"+sample+".rgb")))){
                    Take(0,0,0,0);Take(0,0,0,0);
                    Take(9,0,0,0);Take(0,-6,0,0);
                    Take(0,0,-.032f,.045f);Take(0,0,.032f,-.045f);
                    Take(0,0,.032f,-.045f);Take(0,0,-.032f,.045f);
                    Take(0,0,0,0);
                    Take(0,0,0,.05f);Take(0,0,0,-.05f);
                    Take(0,0,.24f,0);Take(0,0,0,0,.32f);
                    // Same material sampled later, with and without motion.
                    mat.SetFloat("_OffsetY",before-.071f);
                    Take(0,0,0,0);Take(9,0,0,0);
                    mat.SetFloat("_OffsetY",before);
                    // Former shared gameplay anchor. Keep geometry and eye
                    // fixed, changing only the input to the previous mapping.
                    FireSurface.Set(reference,anchor,rot); Take(0,0,0,0);
                    FireSurface.Set(reference,anchor,rot*Quaternion.Euler(0,9,0));Take(0,0,0,0);
                    FireSurface.Set(reference,anchor+Vector3.up*.32f,rot*Quaternion.Euler(-6,0,0));Take(0,0,0,0);
                    mat.SetVector("_AnchorU",worldU);mat.SetVector("_AnchorV",worldV);
                    if(slot!=Count)throw new InvalidOperationException("Incomplete surface series");
                }
                Evidence.Write("fire proof sample={0} deltaFrames={1} time={2} offsetY={3} distance={4} original={5} active={6}",sample,Time.frameCount-sampleFrame,clock,before,distance,stock.shader.name,mat.shader.name);
                if(before!=mat.GetFloat("_OffsetY") || clock!=Time.time || mat.shader!=fixedShader)throw new InvalidOperationException("Render changed flame state");
            }finally{
                RenderTexture.active=saved;
                mat.SetFloat("_OffsetY",before);mat.SetVector("_AnchorU",worldU);mat.SetVector("_AnchorV",worldV);
                saved=null;original=corrected=null;display=null;
                if(cam){cam.targetTexture=null;Object.DestroyImmediate(cam.gameObject);}
                if(subject)Object.DestroyImmediate(subject);
                if(rt){rt.Release();Object.DestroyImmediate(rt);}
                if(cpu)Object.DestroyImmediate(cpu);
                Object.DestroyImmediate(stock);
            }
        }
    }
}
