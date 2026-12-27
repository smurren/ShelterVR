using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    public sealed partial class Observer
    {
        private bool interfaceMode, offlineLife, inPanel, worldActive, worldFirst, worldHooks, interfaceReset,panelCenter=true;
        private static Observer interfaceObserver;
        private bool loadPending, loadingVeil, interfaceControls, departing;
        private int loadedFrame=-1;
        private int opticalWidth,opticalHeight,panelId;
        private bool introProof,skipUiReplay,skipPanelDraw;
        private Material unityPanelMaterial,cursorMaterial;

        // The source copy excludes the desktop pointer. Draw an outlined
        // arrow in the same panel plane, with the exact stock mouse hotspot.
        internal static bool CursorPoint(float u,float v,int width,int height,out float x,out float y)
        {
            x=y=0;
            if(!(u>=0 && u<width && v>=0 && v<height))return false;
            x=.825f*(2*u/width-1);
            y=.825f*(2*v-height)/width;
            return true;
        }
        private void DrawCursor(float x,float y)
        {
            if(!cursorMaterial)cursorMaterial=new Material(@"Shader ""ShelterVR/Pointer"" {
                SubShader {
                    Pass { ZTest Always ZWrite Off Cull Off Blend Off ColorMask RGB Fog { Mode Off } Color (0,0,0,1) }
                    Pass { ZTest Always ZWrite Off Cull Off Blend Off ColorMask RGB Fog { Mode Off } Color (1,1,1,1) }
                } }");
            // The first black vertex is the hotspot. Keep a fixed upper-left
            // tip in panel space even when the tail extends beyond an edge.
            const float dx=.001f,dy=-.001f;
            for(int i=0;i<2;i++){
                if(!cursorMaterial.SetPass(i))return;
                GL.Begin(GL.TRIANGLES);
                try{
                    float a=i==0?0:4;
                    float b=i==0?31:26;
                    float c=i==0?12:14;
                    GL.Vertex3(x+a*dx,y+a*dy,0);
                    GL.Vertex3(x+c*dx,y+b*dy,0);
                    GL.Vertex3(x+b*dx,y+c*dy,0);
                }finally{GL.End();}
            }
        }
        private object introCredit,introPrompt;
        private bool introQueued;
        private int creditFrames,promptFrames;
        private RenderTexture panelTarget;
        private int panelPairs,worldEntries,panelGeneration,offlinePanelGeneration,offlineWorldGeneration;
        [DllImport("sv.dll", CallingConvention=CallingConvention.Cdecl)]
        private static extern int OfflinePanel(int source,int left,int right,int w,int h,int sw,int sh,float[] pose);
        [DllImport(Library, CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
        private static extern int G3Loading(int frame);

        public static void BeforeFadeToLevel(string scene)
        {
            Observer observer=interfaceObserver;
            if(!observer || observer.stopped || !observer.interfaceMode || !observer.initialized)return;
            observer.departing=true;
            GamepadMenu.Context(false);GamepadMenu.Runtime(false);
            Evidence.Write("G4 departure {0} frame={1} qpc={2}",scene,Time.frameCount,Timeline.Now());
        }

        // Called by the two pinned stock async load sites and the stock
        // resolution reload. The original scene request proceeds unchanged.
        public static void BeforeLevelLoad(string scene)
        {
            Observer observer=interfaceObserver;
            if(!observer || observer.stopped || !observer.interfaceMode || !observer.initialized)return;
            try{
                observer.loadPending=true;
                observer.StartLoading("request "+scene);
                GamepadMenu.Context(false);GamepadMenu.Runtime(false);
            }catch(Exception error){observer.FailStereo(error);}
        }
        public static void BeforeIndexedLoad(int level){BeforeLevelLoad("index "+level);}

        private void StartLoading(string stage)
        {
            if(!loadingVeil){
                int result=offlineLife?1:G3Loading(Time.frameCount);
                if(result==0)throw new InvalidOperationException("Loading compositor fade unavailable: "+Marshal.PtrToStringAnsi(G3Failure()));
                loadingVeil=result==1;
            }
            Evidence.Write("G4 loading {0} frame={1} qpc={2} veil={3}",stage,Time.frameCount,Timeline.Now(),loadingVeil);
        }
        private void LoadingPresented(string role)
        {
            if(!loadingVeil)return;
            loadingVeil=false;
            Evidence.Write("G4 loading replacement {0} frame={1} qpc={2}",role,Time.frameCount,Timeline.Now());
        }

        // Read stock pause/lock state before the desktop draw as well as at
        // end of frame. A panel must receive the original completed GUI.
        internal bool UsesPanel()
        {
            return interfaceMode && (!worldActive || !main || !orbit || !player || GamepadMenu.PanelVisible());
        }

        internal static void CreditsCamera()
        {
            // World pairs stop updating camera-facing foliage. Return it to
            // the authored camera under the stock white transition.
            if(interfaceObserver)interfaceObserver.ReleaseNightCover();
        }

        private void DetachWorld()
        {
            ReleaseNightCover();
            FireSurface.End();
            InterfaceGui.ResetScene();
            if(desktop){desktop.Restore();desktop.source=null;UnityObject.Destroy(desktop);}
            desktop=null;
            if(worldActive)TreeProof.Restore();
            if(cubViews!=null){cubViews.Finish();cubViews=null;}
            main=null;orbit=null;player=null;listener=null;tint=null;playerGraphics=null;
            audit=null;worldActive=false;generation=0;anchor=new RenderAnchor();
            LoopTrace.WindOwner(null);
        }

        private void Realize(RenderTexture target)
        {
            RenderTexture saved=RenderTexture.active;
            int mask=eye.cullingMask;
            try{
                eye.cullingMask=0;
                eye.targetTexture=target;
                eye.Render();
            }finally{
                eye.targetTexture=null;eye.cullingMask=mask;RenderTexture.active=saved;
            }
        }
        private bool EnsureInterfaceSource()
        {
            if(panelTarget && panelTarget.IsCreated() && panelTarget.width==Screen.width && panelTarget.height==Screen.height)return true;
            if(unityPanelMaterial)unityPanelMaterial.mainTexture=null;
            if(panelTarget){panelTarget.Release();UnityObject.Destroy(panelTarget);}
            panelTarget=new RenderTexture(Screen.width,Screen.height,0,RenderTextureFormat.ARGB32);
            if(!panelTarget.Create())throw new InvalidOperationException("Interface source allocation failed");
            Realize(panelTarget);
            panelId=panelTarget.GetNativeTextureID();
            if(panelId<=0)throw new InvalidOperationException("Interface source texture name");
            Dispatch(9);
            // Allow the ordinary desktop render to complete again after
            // Unity has realized this new target.
            return false;
        }
        private bool FrameInterface()
        {
            if(unfocused && !offlineDesktop){
                if(initialized&&!suspended)Dispatch(4);
                loadingVeil=false;
                suspended=true;GamepadMenu.Context(false);return true;
            }
            suspended=false;
            if(!initialized){
                // Logo scenes and deferred window setup can rebuild resources.
                // Start at the real localized title camera, before pad navigation.
                string scene=Application.loadedLevelName;
                if(!scene.StartsWith("Menu_") || scene=="Menu_00" || !Camera.main ||
                    recordedMain!=Identity(Camera.main))return true;
                if(launchFocus!=null)launchFocus.Record("initial interface",true);
                StartSession();
                panelCenter=true;
                return true;
            }
            // The outgoing scene may still render while Unity loads. Its
            // images are no longer eligible once the stock request starts.
            if(loadPending){GamepadMenu.Context(false);return true;}
            if(!GameplayScene() && !Application.loadedLevelName.StartsWith("Menu_"))
                throw new InvalidOperationException("Unsupported G4A presentation scene: "+Application.loadedLevelName);
            if(interfaceReset || !eyes[0] || !eyes[1] || !eyes[0].IsCreated() || !eyes[1].IsCreated()){
                if(desktop)desktop.source=null;
                StartLoading("retire generation");
                Dispatch(10);
                ReleaseTargets(0);
                if(unityPanelMaterial)unityPanelMaterial.mainTexture=null;
                if(panelTarget){panelTarget.Release();UnityObject.Destroy(panelTarget);}
                panelTarget=null;panelId=0;
                AllocateWorld();interfaceReset=false;
                Evidence.Write("G4 eye generation renewed frame={0} scene={1}",Time.frameCount,Application.loadedLevelName);
                return true;
            }
            if(!desktop)FindScene();
            if(desktop && !GamepadMenu.PanelVisible()){
                if(!worldActive){
                    StartStereo();
                    worldActive=true;worldFirst=true;worldEntries++;
                    recenter=true;
                    Evidence.Write("G4 world entry {0} frame={1}",worldEntries,Time.frameCount);
                }
                if(inPanel)Evidence.Write("G4 close interface frame={0}",Time.frameCount);
                inPanel=false;
                interfaceControls=!departing && !Paused();
                GamepadMenu.Context(interfaceControls);
                if(offlineLife && interfaceControls && IntroProofReady())GamepadMenu.ProofWorld(player.transform,main);
                if(offlineLife && motionProof && Environment.GetEnvironmentVariable("SHELTERVR_G4_WORLD_CONTROL")=="1"){
                    // Same title and resource warm-up, then the accepted G3 world loop.
                    OfflinePanel(0,0,0,0,0,0,0,data);
                    if(cursorMaterial){UnityObject.Destroy(cursorMaterial);cursorMaterial=null;}
                    if(unityPanelMaterial){UnityObject.Destroy(unityPanelMaterial);unityPanelMaterial=null;}
                    if(panelTarget){panelTarget.Release();UnityObject.Destroy(panelTarget);panelTarget=null;}
                    GamepadMenu.Stop();desktop.interfaceOwner=null;interfaceMode=false;
                    Evidence.Write("G4 matched world control begins frame={0}",Time.frameCount);
                }
                return false;
            }
            GamepadMenu.Context(false);
            // Only the real menus and the final camera sequence use the panel. A new world
            // with unfinished camera/actor initialization stays under the
            // compositor loading fade; its first picture must be stereo.
            if((!worldActive && !Application.loadedLevelName.StartsWith("Menu_")) || Application.loadedLevelName=="Menu_00")return true;
            if(!inPanel){
                inPanel=true;panelCenter=true;
                Evidence.Write("G4 open interface level={0} frame={1}",Application.loadedLevelName,Time.frameCount);
            }
            if(desktop){desktop.Restore();desktop.source=null;}
            if(!EnsureInterfaceSource())return true;
            int result=Dispatch(panelCenter?6:5);
            if(result==2){GamepadMenu.Runtime(false);return true;}
            if(result!=1)throw new InvalidOperationException("Interface pose failed");
            if(panelGeneration!=(int)data[32]){
                panelGeneration=(int)data[32];
                Evidence.Write("G4 interface centered generation={0} frame={1}",data[32],Time.frameCount);
                panelCenter=false;
            }
            if(!skipPanelDraw)DrawUnityPanel();
            result=Dispatch(7);
            if(result==2){GamepadMenu.Runtime(false);return true;}
            if(result!=1)throw new InvalidOperationException("Interface submission failed");
            GamepadMenu.Runtime(!departing);
            LoadingPresented("panel");
            if(++panelPairs==1)Evidence.Write("G4 first interface pair {0}x{1}",Screen.width,Screen.height);
            return true;
        }

        private void DrawTutorials()
        {
            if(!skipUiReplay)InterfaceGui.Composite(eyes[0],eyes[1],data);
        }

        // Same tracking-space clip projection as the qualified original panel.
        // Unity owns the draw, following the native source copy at pose acquire.
        private void DrawUnityPanel()
        {
            if(!unityPanelMaterial)unityPanelMaterial=new Material(@"Shader ""ShelterVR/Panel"" {
                Properties { _MainTex (""Image"",2D)=""white"" {} }
                SubShader { Pass { ZTest Always ZWrite Off Cull Off Blend Off ColorMask RGB
                    Fog { Mode Off } SetTexture [_MainTex] { combine texture }
                } } }");
            if(!unityPanelMaterial.shader || !unityPanelMaterial.shader.isSupported)throw new InvalidOperationException("Unity panel shader unavailable");
            if(unityPanelMaterial.mainTexture!=panelTarget)unityPanelMaterial.mainTexture=panelTarget;
            RenderTexture saved=RenderTexture.active;
            float x=.825f,y=x*Screen.height/Screen.width;
            Vector3 mouse;
            float cursorX=0,cursorY=0;
            bool cursor=GamepadMenu.Pointer(out mouse) &&
                CursorPoint(mouse.x,mouse.y,Screen.width,Screen.height,out cursorX,out cursorY);
            // Exercise the center and four quadrants in the existing guarded
            // readback frames. No pointer injection in normal launches.
            if(offlineLife && (panelPairs==0 || (panelPairs<480 && panelPairs%120==119)) &&
                Environment.GetEnvironmentVariable("SHELTERVR_G4_NO_PANEL_READBACK")=="0"){
                int quadrant=(panelPairs+1)/120-1;
                float u=quadrant<0?.5f:(quadrant&1)==0?.25f:.75f;
                float v=quadrant<0?.5f:quadrant<2?.25f:.75f;
                cursor=CursorPoint(Screen.width*u,Screen.height*v,Screen.width,Screen.height,out cursorX,out cursorY);
            }
            try{
                for(int eyeIndex=0;eyeIndex<2;eyeIndex++){
                    int o=eyeIndex*16;
                    float dx=-data[o+3],dy=-data[o+7],dz=1.8f-data[o+11];
                    float a=data[o]*dx+data[o+4]*dy+data[o+8]*dz;
                    float b=data[o+1]*dx+data[o+5]*dy+data[o+9]*dz;
                    float c=data[o+2]*dx+data[o+6]*dy+data[o+10]*dz;
                    float px=data[o+12],py=data[o+13],ox=data[o+14],oy=data[o+15];
                    Matrix4x4 projection=new Matrix4x4();
                    projection.SetColumn(0,new Vector4(px*data[o]-ox*data[o+2],py*data[o+1]-oy*data[o+2],data[o+2],data[o+2]));
                    projection.SetColumn(1,new Vector4(px*data[o+4]-ox*data[o+6],py*data[o+5]-oy*data[o+6],data[o+6],data[o+6]));
                    projection.SetColumn(2,new Vector4(0,0,1,0));
                    projection.SetColumn(3,new Vector4(px*a-ox*c,py*b-oy*c,c-.1f,c));
                    RenderTexture.active=eyes[eyeIndex];
                    GL.PushMatrix();
                    try{
                        GL.Clear(false,true,Color.black);
                        GL.LoadIdentity();GL.LoadProjectionMatrix(projection);
                        if(!unityPanelMaterial.SetPass(0))throw new InvalidOperationException("Unity panel pass unavailable");
                        GL.Begin(GL.TRIANGLES);
                        try{
                            GL.TexCoord2(0,0);GL.Vertex3(-x,-y,0);
                            GL.TexCoord2(1,0);GL.Vertex3(x,-y,0);
                            GL.TexCoord2(1,1);GL.Vertex3(x,y,0);
                            GL.TexCoord2(0,0);GL.Vertex3(-x,-y,0);
                            GL.TexCoord2(1,1);GL.Vertex3(x,y,0);
                            GL.TexCoord2(0,1);GL.Vertex3(-x,y,0);
                        }finally{GL.End();}
                        if(cursor)DrawCursor(cursorX,cursorY);
                    }finally{GL.PopMatrix();}
                }
            }finally{RenderTexture.active=saved;}
        }

        private bool IntroProofReady()
        {
            if(!introProof || Application.loadedLevelName!="01_Forest")return true;
            if(!introQueued){
                if(introCredit==null || introPrompt==null)throw new InvalidOperationException("Missing serialized intro artwork");
                Type type=game.GetType("TutorialManager",true);
                object manager=type.GetMethod("get_Get",Fields).Invoke(null,null);
                var add=type.GetMethod("AddTutorial",Fields);
                add.Invoke(manager,new object[]{introCredit});
                add.Invoke(manager,new object[]{introPrompt});
                introQueued=true;
                Evidence.Write("G4 controlled original credit and prompt queued frame={0}",Time.frameCount);
            }
            if(creditFrames<100 || promptFrames<100)return false;
            Evidence.Write("G4 intro UI proof credits={0} prompts={1} replay={2}",creditFrames,promptFrames,!skipUiReplay);
            introProof=false;
            return true;
        }
    }

    // Stock OnGUI still runs once and remains responsible for its timing,
    // art, placement and color. Replay its two texture draws on world eyes.
    public static class InterfaceGui
    {
        private struct Graphic { internal Rect rect;internal Texture image;internal Color color; }
        private static readonly Graphic[] items=new Graphic[4];
        private static int frame=-1,count;
        private static Material material;
        private static int measuredFrame=-1, flags;
        private static long stockCycles,composeCycles,inputCycles;
        private static int[] creditIds;
        internal static void SetCredits(int[] ids){creditIds=ids;}

        private static void MeasureFrame()
        {
            if(measuredFrame==Time.frameCount)return;
            measuredFrame=Time.frameCount;flags=0;
            stockCycles=composeCycles=inputCycles=0;
        }
        internal static void InputCost(long cycles){MeasureFrame();inputCycles+=cycles;}
        internal static void Record(ref Timeline.Sample sample)
        {
            if(measuredFrame!=sample.frame)return;
            sample.uiFlags=flags;sample.uiStock=stockCycles;
            sample.uiComposite=composeCycles;sample.padCycles=inputCycles;
        }
        public static void Draw(Rect rect,Texture image)
        {
            bool record=GamepadMenu.Enabled && Event.current.type==EventType.Repaint;
            long before=record?Timeline.Cycles():0;
            GUI.DrawTexture(rect,image);
            if(!record)return;
            MeasureFrame();stockCycles+=Timeline.Cycles()-before;
            if(rect.width>=Screen.width && rect.height>=Screen.height)flags|=1;
            else flags|=image && creditIds!=null && Array.IndexOf(creditIds,image.GetInstanceID())>=0?4:2;
            if(frame!=Time.frameCount){frame=Time.frameCount;count=0;}
            if(count<items.Length)items[count++]=new Graphic{rect=rect,image=image,color=GUI.color};
        }

        // Cache the stock styled glyphs once during repaint. The original GUI
        // controls the text, placement and per-frame fade on both outputs.
        private static RenderTexture day;
        private static void ReleaseDay(){
            if(day){day.Release();UnityObject.Destroy(day);}
            day=null;
        }
        public static void DayLabel(Rect rect,string text,GUIStyle style)
        {
            GUI.Label(rect,text,style);
            if(Application.loadedLevelName!="Nurture" || Event.current.type!=EventType.Repaint || frame!=Time.frameCount)return;
            if(!day || !day.IsCreated()){
                ReleaseDay();
                day=new RenderTexture(Screen.width,Screen.height,0,RenderTextureFormat.ARGB32);
                RenderTexture saved=RenderTexture.active;
                Color fade=GUI.color;
                try{
                    RenderTexture.active=day;
                    GL.Clear(false,true,Color.clear);
                    GUI.color=Color.white;
                    style.Draw(rect,new GUIContent(text),false,false,false,false);
                }finally{GUI.color=fade;RenderTexture.active=saved;}
                Evidence.Write("Nurture label cached frame={0} rect={1}",Time.frameCount,rect);
            }
            flags|=16;
            if(count<items.Length)items[count++]=new Graphic{rect=new Rect(0,0,Screen.width,Screen.height),image=day,color=GUI.color};
        }

        internal static void ResetScene(){ReleaseDay();count=0;frame=-1;creditIds=null;}
        internal static void Composite(RenderTexture left,RenderTexture right,float[] pose)
        {
            bool graphics=frame==Time.frameCount && count>0;
            if(!ReferenceEquals(day,null) && (measuredFrame!=Time.frameCount || (flags&16)==0))ReleaseDay();
            if(!graphics)return;
            long before=Timeline.Cycles();
            if(!material)material=new Material(@"Shader ""ShelterVR/Gui"" {
                Properties { _MainTex (""Image"",2D)=""white"" {} _Tint (""Tint"",Color)=(1,1,1,1) }
                SubShader { Pass { ZTest Always ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha ColorMask RGB
                    Fog { Mode Off } SetTexture [_MainTex] { constantColor [_Tint] combine texture * constant }
                } } }");
            if(!material.shader || !material.shader.isSupported)throw new InvalidOperationException("Tutorial composition shader unavailable");
            RenderTexture saved=RenderTexture.active;
            try{
                for(int eye=0;eye<2;eye++){
                    RenderTexture target=eye==0?left:right;
                    RenderTexture.active=target;
                    GL.PushMatrix();
                    try{
                        GL.LoadPixelMatrix(0,target.width,target.height,0);
                        for(int i=0;i<count;i++){
                            Graphic g=items[i];if(!g.image)continue;
                            bool fade=g.rect.width>=Screen.width && g.rect.height>=Screen.height && !ReferenceEquals(g.image,day);
                            float width=target.width,height=target.height;
                            // Preserve the stock artwork aspect in angular space.
                            float sx=width*.55f/Screen.width;
                            float sy=sx*height*pose[eye*16+13]/(width*pose[eye*16+12]);
                            Rect r=fade?new Rect(0,0,width,height):new Rect(
                                width*(.5f-pose[eye*16+14]*.5f)+(g.rect.x-Screen.width*.5f)*sx,
                                height*(.5f+pose[eye*16+15]*.5f)+(g.rect.y-Screen.height*.5f)*sy,
                                g.rect.width*sx,g.rect.height*sy);
                            material.SetColor("_Tint",g.color);
                            Graphics.DrawTexture(r,g.image,material);
                        }
                    }finally{GL.PopMatrix();}
                }
            }finally{RenderTexture.active=saved;MeasureFrame();composeCycles+=Timeline.Cycles()-before;}
        }
        internal static void Finish(){
            if(material)UnityEngine.Object.Destroy(material);
            material=null;ResetScene();
        }
    }
}

