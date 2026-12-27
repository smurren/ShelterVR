using System;
using System.Collections.Generic;
using UnityEngine;
using UnityObject=UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Only reachable from the guard's simulated private menu. Keep simulation
    // live and replace the two-eye render anchor, never the gameplay camera.
    internal static class ChapterProof
    {
        internal static bool Active, Finished, Ending, BackAtRoll;
        static bool isolate,fire,pixels,nearFire,cycle,reverse;
        internal static bool Nurture { get {return Active && chapter==6;} }
        internal static int PixelTick;
        internal static bool Images { get {return Active && pixels;} }

        [System.Runtime.InteropServices.DllImport("sv.dll", CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]
        static extern int OfflineAudioTrace(int enabled);
        static int entries,step,warm,chapter;
        internal static void CaptureRoll(){
            if(Ending && OfflineAudioTrace(21)!=1)throw new InvalidOperationException("Ending proof unavailable");
        }
        static readonly string[] levels={"","01_Forest","02_Fire_01","03_Water","04_Night","05_Forest","Nurture"};
        const int Period=180;
        static readonly List<Renderer> hidden=new List<Renderer>();
        internal static void Configure()
        {
            string route=Environment.GetEnvironmentVariable("SHELTERVR_G4_CHAPTERS");
            entries=route=="Repeat"?3:route=="Tour"?2:route=="Direct"?1:0;
            chapter=Array.IndexOf(new string[]{"","Check1","Check2","Check3","Check4","Check5","Nurture"},route);
            if(chapter>0)entries=1;
            Active=entries!=0;
            if(!Active)return;
            string ending=Environment.GetEnvironmentVariable("SHELTERVR_PROOF_ENDING");
            Ending=chapter==5 && (ending=="Back" || ending=="Natural");
            BackAtRoll=ending=="Back";
            string policy=Environment.GetEnvironmentVariable("SHELTERVR_STREAM_POLICY");
            reverse=policy=="Reverse";cycle=reverse || policy=="Cycle";
            nearFire=Environment.GetEnvironmentVariable("SHELTERVR_G4_FIRE_VIEWS")=="1";
            pixels=Environment.GetEnvironmentVariable("SHELTERVR_G4_PROOF_IMAGES")=="1";

            isolate=Environment.GetEnvironmentVariable("SHELTERVR_G4_ISOLATE")=="1";
        }
        internal static string Action(string type,int stage)
        {
            if(chapter==6){
                if(type=="ContentMenu")return "Nurture";
                if(type=="NurtureMenu")return "NewGame";
                if(type=="MainMenu")return stage==0?"Content":"Exit";
                if(type=="PauseMenu" && stage==3)return "Resume";
            }
            if(type=="PauseMenu")return "Exit";
            if(type!="MainMenu")return null;
            if(Ending && stage>0)return "Exit";
            return stage>=2*entries?"Exit":stage==0&&(entries>1 || chapter>1)?"Continue":"NewGame";
        }
        internal static void Begin()
        {
            fire=Application.loadedLevelName=="02_Fire_01";
            if(chapter>0){
                if(Application.loadedLevelName!=levels[chapter])throw new InvalidOperationException("Wrong chapter "+Application.loadedLevelName);
                Evidence.Write("verified chapter={0} scene={1}",chapter,Application.loadedLevelName);
                foreach(Component c in UnityObject.FindObjectsOfType(typeof(MonoBehaviour))){
                    string name=c.GetType().Name;
                    if(name.EndsWith("Trigger") || name=="Bird" || name=="FireArea" || name=="RiverWave" ||
                        name=="CameraScene" || (chapter==6 && (name=="NurtureCete" || name=="Food")) || name=="PlayerPhysics" || name=="PlayerChild" || name=="MouseCamera"){
                        string fields="";
                        foreach(System.Reflection.FieldInfo f in c.GetType().GetFields(System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)){
                            if(f.Name=="_loadLevel" || f.Name=="_type" || f.Name=="_size" || f.Name=="_timeSinceFed" || f.Name=="_state")
                                fields+=" "+f.Name+"="+f.GetValue(c);
                        }
                        Evidence.Write("route {0} {1} {2}{3}",name,c.name,c.transform.position,fields);
                    }
                }
            }
            else if(!fire && Application.loadedLevelName!="01_Forest")throw new InvalidOperationException("Unexpected survey scene");
            sweeping=chapter==4 && Environment.GetEnvironmentVariable("SHELTERVR_NIGHT_COVER")=="1";
            leg=walk=0;steerX=steerY=runAxis=turnAxis=0;
            stop=hold=0;
            valleyBench=chapter==5 && Environment.GetEnvironmentVariable("SHELTERVR_VALLEY_BENCH")=="1";
            riverBench=chapter==3 && Environment.GetEnvironmentVariable("SHELTERVR_RIVER_BENCH")=="1";
            step=leg=walk=bankHold=0;riverPitch=0; warm=chapter==6?1500:360; PixelTick=0; Finished=false;
            Evidence.Write("chapter survey begin fire={0} cameras={1} observers={2} renderers={3}",fire,
                UnityObject.FindObjectsOfType(typeof(Camera)).Length,UnityObject.FindObjectsOfType(typeof(Observer)).Length,
                UnityObject.FindObjectsOfType(typeof(Renderer)).Length);
        }
        static void Control(int group)
        {
            foreach(Renderer renderer in hidden)if(renderer)renderer.enabled=true;
            hidden.Clear();
            if(!fire || group==0 || group>=5)return;
            Dictionary<string,int> counts=new Dictionary<string,int>();
            foreach(Renderer renderer in UnityObject.FindObjectsOfType(typeof(Renderer))){
                if(!renderer.enabled)continue;
                string type=renderer.GetType().Name;
                Material m=renderer.sharedMaterial;
                string material=m?m.name:"";
                bool particle=type.IndexOf("Particle")>=0;
                if(!particle || !((group==1||group==3) && (material=="ParticleSot01" || material=="ParticleSparks01") ||
                    group==4 && material=="Smoke01"))continue;
                string key=type+" "+material;
                if(!counts.ContainsKey(key))counts[key]=0;
                counts[key]++;
                hidden.Add(renderer);renderer.enabled=false;
            }
            foreach(KeyValuePair<string,int> pair in counts)
                Evidence.Write("chapter family {0} n={1}",pair.Key,pair.Value);
        }
        // Private synthetic desktop only. Match the later Night stop, both
        // sweep directions, the approach and the cheap reverse view.
        internal static Quaternion NightView(ref Timeline.Sample r,ref Vector3 lampAnchor)
        {
            if(step==0){
                if(leg<1 || leg>=path.Length || warm!=200)return Quaternion.AngleAxis(r.heading,Vector3.up);
                // Also measure a moving family and the actual near light at
                // the first scare and approach. Do not steer via this anchor.
                float angleWalk=-46f+8f*Mathf.Sin(walk*.019f);
                Quaternion turn=Quaternion.AngleAxis(angleWalk,Vector3.up);
                r.origin=r.visualPlayer+Vector3.up*12.95f-turn*Vector3.forward*8.5f;
                r.heading=angleWalk;
                return turn*Quaternion.AngleAxis(-4f,Vector3.right);
            }
            int i=step-1;
            float yaw=-51.5f,pitch=-3.1f,roll=-1.9f;
            float y=i<240?25.96f:37.55f;
            if(i>=240 && i<390){
                float t=(i-240)/150f;
                y=25.96f+11.59f*t;
                yaw+=Mathf.Lerp(30*Mathf.Sin(2*Mathf.PI*120/220),0,t)-18*Mathf.Sin(Mathf.PI*t);
            }else if(i<240 || (i>=630 && i<1830)){
                float t=i<240?i-120:i-630;
                if(i<240)yaw+=30*Mathf.Sin(2*Mathf.PI*t/220);
                else if(i<1230)yaw+=37*Mathf.Sin(2*Mathf.PI*t/400);
                else{
                    yaw-=37*Mathf.Sin(2*Mathf.PI*(t-600)/300);
                    pitch=Mathf.Lerp(-3.1f,-1.5f,(t-600)/60);
                }
            }else if(i>=1830 && i<2070)yaw=152;
            else if(i>=2790){
                // Capture-free. Sustain the most expensive bin, then cross it
                // sixteen times at the observed range of turn rates.
                pitch=-2;
                float time=i-3310;
                yaw=-35;
                if(time>=0){
                    float phase=2*Mathf.PI*time/260;
                    yaw=-49+36*Mathf.Sin(phase+.4f);
                }
            }
            float angle=yaw-4.4f;
            r.origin=new Vector3(-21.56f,y,-305.77f)-Quaternion.AngleAxis(angle,Vector3.up)*Vector3.forward*6.6f;
            if(i>=2070 && i<2790){
                float wave=Mathf.Sin(2*Mathf.PI*(i-2190)/180f);
                bool early=i>=2430;
                lampAnchor=early ? new Vector3(28.67f,28.7f,-348.74f) : new Vector3(-.1f,25.5f,-325.87f);
                float offset=(early?7:10)*wave;
                yaw=(early?-49.2f:-43)+offset;
                pitch=early?-4:-11;
                Vector3 arm=early?new Vector3(7.14f,0,-5.1f):new Vector3(6,0,-6);
                r.origin=(early?new Vector3(35.81f,41.59f,-353.84f):new Vector3(5.9f,32.43f,-331.87f))
                    +Quaternion.AngleAxis(offset,Vector3.up)*arm-arm;
            }
            r.heading=yaw;
            return Quaternion.AngleAxis(yaw,Vector3.up)*Quaternion.AngleAxis(pitch,Vector3.right)*
                Quaternion.AngleAxis(roll,Vector3.forward);
        }
        static readonly int[] stages={0,240,390,630,1230,1830,2070,2430,2790,3310};
        static void Sweep(int frame){
            if(Array.IndexOf(stages,step)>=0){
                if(OfflineAudioTrace(15)!=1)throw new InvalidOperationException("Night survey rejected");
                Evidence.Write("chapter block frame={0} sweep={1}",frame,step);
            }
            ++step;
            if(step==121 || step==511 || step==696 || step==1400 || step==2191 || step==2551)PixelTick=step;
            if(step==5390){
                Finished=true;
                Evidence.Write("chapter survey complete fire=False step={0} hidden=0",step);
            }
        }
        // Guarded checkpoint only. Let the stock motion and triggers run.
        internal static float steerX,steerY,runAxis,turnAxis;
        static bool sweeping;
        static int leg,walk;
        static readonly Vector3[] path={
            new Vector3(37,0,-352),new Vector3(29,0,-349),new Vector3(5,0,-326),
            new Vector3(-12,0,-308),new Vector3(-18,0,-307),new Vector3(-21.56f,0,-305.77f)};
        static bool Walk(Timeline.Sample r,Vector3[] path){
            steerX=steerY=runAxis=turnAxis=0;
            if(leg>=path.Length)return false;
            if(++walk>(valleyBench?40000:6500)){
                Evidence.Write("Night walk expired leg={0} at={1}",leg,r.player);
                leg=path.Length;return false;
            }
            Vector3 target=path[leg]-r.player;
            target.y=0;
            float range=target.magnitude;
            float reach=valleyBench?(leg>=51 && leg<=56?.45f:1.15f):(leg==path.Length-1?.17f:1.15f);
            if(range<reach){
                Evidence.Write((valleyBench?"Valley":riverBench?"River":"Night")+" walk leg={0} at={1} frame={2}",leg,r.player,r.frame);
                ++leg;
                return true;
            }
            Vector3 stick=Quaternion.AngleAxis(-r.yaw,Vector3.up)*target.normalized;
            steerX=stick.x;steerY=-stick.z;runAxis=range>2?-1:0;
            return true;
        }
        static readonly Vector3[] bankPath={
            new Vector3(77.6f,0,-35.8f),new Vector3(76.7f,0,-29.9f),new Vector3(70.33f,0,-15.97f),
            new Vector3(67.9f,0,-7.9f),new Vector3(56.2f,0,13.4f),new Vector3(36.6f,0,27.8f),
            new Vector3(24.7f,0,28),new Vector3(15,0,33),new Vector3(15.6f,0,24.77f)};
        static bool riverBench,valleyBench;
        static int bankHold;
        internal static float riverPitch;
        static void River(ref Timeline.Sample r){
            int i=step;
            if(i==800 && leg<bankPath.Length){
                if(leg==3 && bankHold<360){
                    if(bankHold==0)Evidence.Write("River bank frame={0} player={1}",r.frame,r.player);
                    steerX=steerY=runAxis=turnAxis=0;
                    r.heading=-87+15*Mathf.Sin(bankHold*.019f);
                    r.origin=r.visualPlayer+Vector3.up*2.2f-Quaternion.AngleAxis(r.heading+10,Vector3.up)*Vector3.forward*11.7f;
                    if(++bankHold==160)PixelTick=801;
                    riverPitch=-6.6f;
                }else{
                    Walk(r,bankPath);
                    r.heading=-63+23*Mathf.Sin(walk*.012f);
                    r.origin=r.visualPlayer+Vector3.up*2.2f-Quaternion.AngleAxis(r.heading,Vector3.up)*Vector3.forward*7;
                    riverPitch=0;
                }
                return;
            }
            if(i==0 || i==480 || i==800 || i==1340 || i==1800 || i==2400 || i==4480){
                if(OfflineAudioTrace(15)!=1)throw new InvalidOperationException("River survey rejected");
                Evidence.Write("chapter block frame={0} river={1}",r.frame,i);
            }
            float yaw=-81, height=13;
            riverPitch=1.5f;
            if(i<800){
                yaw=i<480?-50:-52+38*Mathf.Sin((i-480)*.019f);
                height=2.23f;
                riverPitch=2;
            }else if(i<1340){
                height=Mathf.Lerp(1,13,(i-1100)/240f);
                yaw=-84+18*Mathf.Sin(i*.018f);
            }else if(i>=2400 && i<4480){
                yaw=-79+34*Mathf.Sin((i-2400)*2*Mathf.PI/260);
                riverPitch=-1+8*Mathf.Sin((i-2400)*.007f);
            }else if(i>=4480)yaw=-170;
            if(i<800)r.origin=r.visualPlayer+Vector3.up*height-Quaternion.AngleAxis(yaw-3,Vector3.up)*Vector3.forward*6.6f;
            else r.origin=r.visualPlayer+Vector3.up*height-Quaternion.AngleAxis(yaw+6,Vector3.up)*Vector3.forward*11.6f;
            r.heading=yaw;
            if(i==120 || i==590 || i==970 || i==1520 || i==1940)PixelTick=i+1;
            if(++step==4720){
                Finished=true;
                Evidence.Write("chapter survey complete fire=False step={0} hidden=0",step);
            }
        }

        // Steering targets sampled from the completed private controller route.
        // Never reposition the player or restore an intermediate simulation.
        static readonly Vector3[] trail={
            new Vector3(405f,0,205f),new Vector3(406f,0,196f),new Vector3(414f,0,193f),
            new Vector3(413.9f,0,188.6f),new Vector3(411.1f,0,185.8f),new Vector3(405.3f,0,180.2f),
            new Vector3(390.3f,0,174.4f),new Vector3(384.3f,0,169.1f),new Vector3(364.0f,0,156.2f),
            new Vector3(343.7f,0,143.2f),new Vector3(326.61f,0,125.19f),new Vector3(327.0f,0,117.4f),
            new Vector3(333.0f,0,112.1f),new Vector3(351.4f,0,96.4f),new Vector3(369.9f,0,81.1f),
            new Vector3(363.7f,0,75.9f),new Vector3(355.8f,0,74.4f),new Vector3(332.0f,0,71.2f),
            new Vector3(308.5f,0,65.4f),new Vector3(320.3f,0,56.2f),new Vector3(337.1f,0,38.9f),
            new Vector3(351.1f,0,19.6f),new Vector3(351.6f,0,11.5f),new Vector3(346.1f,0,5.7f),
            new Vector3(338.2f,0,4.5f),new Vector3(314.1f,0,4.6f),new Vector3(290.2f,0,8.6f),
            new Vector3(266.1f,0,7.7f),new Vector3(259.8f,0,22.3f),new Vector3(265.4f,0,28.2f),
            new Vector3(263.0f,0,52.2f),new Vector3(269.4f,0,57.1f),new Vector3(271.8f,0,64.8f),
            new Vector3(271.5f,0,72.8f),new Vector3(275.7f,0,79.6f),new Vector3(280.6f,0,94.8f),
            new Vector3(279.2f,0,102.7f),new Vector3(271.7f,0,105.6f),new Vector3(256.5f,0,100.2f),
            new Vector3(237.5f,0,85.6f),new Vector3(222.5f,0,91.4f),new Vector3(214.6f,0,89.6f),
            new Vector3(212.4f,0,81.9f),new Vector3(212.0f,0,65.7f),new Vector3(184.2f,0,80.9f),
            new Vector3(177.0f,0,84.4f),new Vector3(154.6f,0,93.3f),new Vector3(131.7f,0,100.9f),
            new Vector3(107.9f,0,104.5f),new Vector3(83.6f,0,105.6f),new Vector3(59.6f,0,109.7f),
            new Vector3(45,0,111.4f),new Vector3(43.3f,0,112.5f),new Vector3(41.3f,0,112.7f),
            new Vector3(35.8f,0,110.6f),new Vector3(33.55f,0,108.9f),new Vector3(32.2f,0,106.2f),new Vector3(30.3f,0,104.7f),new Vector3(14.4f,0,105.3f),
            new Vector3(8.2f,0,110.4f),new Vector3(-7.4f,0,113.5f),new Vector3(-19.9f,0,103.4f),
            new Vector3(-43.7f,0,101.9f),new Vector3(-51.6f,0,103.0f),new Vector3(-61.5f,0,115.5f),
            new Vector3(-69.1f,0,118.3f),new Vector3(-73.2f,0,125.2f),new Vector3(-80.0f,0,129.5f),
            new Vector3(-87.9f,0,131.1f),new Vector3(-103.9f,0,129.5f),new Vector3(-116.6f,0,119.4f),
            new Vector3(-132.5f,0,118.3f),new Vector3(-134.25f,0,118.2f)};

        static int stop,hold;
        static readonly int[] stops={1,4,11,45,62,67,73};
        static void Valley(ref Timeline.Sample r){
            if(leg<stops[stop]){
                Walk(r,trail);
                if(walk%1200==0)Evidence.Write("Valley walking leg={0} at={1} frame={2}",leg,r.player,r.frame);
                r.heading=leg<12?-111:leg<40?-120:leg<60?-76:leg<67?-68:-105;
                float h=leg<12?11:leg<60?4:1.2f;
                r.origin=r.visualPlayer+Vector3.up*h-Quaternion.AngleAxis(r.heading,Vector3.up)*Vector3.forward*(leg<60?8:4);
                riverPitch=2;
                return;
            }
            steerX=steerY=runAxis=turnAxis=0;
            int i=hold++;
            if(i==0){
                if(OfflineAudioTrace(15)!=1)throw new InvalidOperationException("Valley survey rejected");
                Evidence.Write("chapter block frame={0} stop={1} player={2}",r.frame,stop,r.player);
            }
            float angle=stop==0?-109:stop==1?-120:stop==2?-102:stop==3?-59:stop==4?-104:stop==5?-68:-110;
            float height=stop==0?12.9f:stop==1?8.9f:stop==2?6.4f:stop==3?4.6f:1.2f;
            if(i>=240){
                // Exercise actual stock-camera updates too. The render probe
                // still independently repeats the same sector on every build.
                turnAxis=.85f*Mathf.Cos((i-240)*2*Mathf.PI/260);
                angle+=54*Mathf.Sin((i-240)*2*Mathf.PI/260);
                if(i>=760)height=Mathf.Lerp(height,stop>3?9:2.2f,(i-760)/100f);
            }
            r.heading=angle;
            r.origin=r.visualPlayer+Vector3.up*height-Quaternion.AngleAxis(angle+(stop==3?-16:0),Vector3.up)*Vector3.forward*(stop==2||stop==3?9.7f:stop>=4&&stop<=5?4:6);
            riverPitch=i<240?1:4*Mathf.Sin(i*.013f);
            if(i==120)PixelTick=stop*1200+i+1;
            if(hold==(stop==0 || stop==2 || stop==6?1180:stop==3 || stop==4?180:575)){
                Evidence.Write("Valley resume frame={0} stop={1}",r.frame,stop);
                ++stop;hold=0;turnAxis=0;
                if(stop==stops.Length){
                    Finished=true;
                    Evidence.Write("chapter survey complete fire=False step={0} hidden=0",walk);
                }
            }
        }
        internal static void View(ref Timeline.Sample r,bool controls)
        {
            PixelTick=0;
            if(OfflineAudioTrace(-r.frame)!=1)throw new InvalidOperationException("Profile start");
            if(Finished || !controls)return;
            if(sweeping && warm==200 && Walk(r,path))return;
            if(chapter==6 && warm>0){
                steerY=warm<1000 && warm>800?-1:0;
                turnAxis=warm<800 && warm>650?.45f:0;
            }
            if(warm>0){--warm;return;}
            if(sweeping){Sweep(r.frame);return;}
            if(valleyBench){Valley(ref r);return;}
            if(chapter==3 && riverBench){
                River(ref r);
                return;
            }
            int index=step%Period, view=step/Period%3, group=step/(3*Period);
            if(index==0){
                if(view==0 && isolate)Control(group);
                if(view==0 && cycle && OfflineAudioTrace((group==1)!=reverse?18:17)!=1)
                    throw new InvalidOperationException("Transfer switch refused");
                if(OfflineAudioTrace(15)!=1)throw new InvalidOperationException("Survey statistics");
                Evidence.Write("chapter block frame={0} fire={1} group={2} view={3} hidden={4}",r.frame,fire,group,view,hidden.Count);
            }
            float yaw=(fire?(view==0?120:view==1?90:178):(view==0?-102:view==1?-147:-102))+14f*Mathf.Sin(2*Mathf.PI*index/Period);
            Vector3 center=fire?(view==1?new Vector3(-424.77f,33.67f,-260.55f):new Vector3(-429.06f,33.64f,-225.96f)):
                new Vector3(58.91f,view==2?27.3f:39.25f,202.98f);
            if(fire && nearFire){
                yaw=(view==2?38:110)+14f*Mathf.Sin(2*Mathf.PI*index/Period);
                center=view==2?new Vector3(-368.1f,19.7f,-316):new Vector3(-430.5f,view==0?33.5f:21,-235.9f);
            }
            if(chapter>0){
                r.heading+=(view==0?0:view==1?45:-45);
                if(index==120)PixelTick=step+1;
            }else{
                r.heading=yaw;
                r.origin=center-Quaternion.Euler(0,yaw,0)*Vector3.forward*6;
            }
            if(pixels && index==120 && group==0)PixelTick=step+1+(fire?10000:0);

            if(++step==3*Period*(chapter>0?1:isolate && fire?6:pixels?1:3)){
                Finished=true;
                Evidence.Write("chapter survey complete fire={0} step={1} hidden={2}",fire,step,hidden.Count);
            }
        }
        internal static void Day(RenderTexture[] eyes,float[] pose)
        {
            if(chapter!=6 || warm!=1440)return;
            RenderTexture saved=RenderTexture.active;
            Texture2D crop=new Texture2D(512,256,TextureFormat.ARGB32,false);
            try{
                for(int i=0;i<2;i++){
                    RenderTexture t=eyes[i];
                    RenderTexture.active=t;
                    int x=(int)(t.width*(.5f-pose[i*16+14]*.5f));
                    int y=(int)(t.height*(.5f-pose[i*16+15]*.5f));
                    Color32[] pixels=VisibilityProof.Read(crop,t,new Rect(x-256,y-128,512,256));
                    int ink=0;
                    byte[] red=new byte[pixels.Length];
                    for(int j=0;j<red.Length;j++)if((red[j]=pixels[j].r)>100)ink++;
                    Evidence.Write("Nurture day eye={0} ink={1}",i,ink);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(Environment.GetEnvironmentVariable("SHELTERVR_G3_RUN"),"day"+i+".red"),red);
                }
            }finally{RenderTexture.active=saved;UnityObject.Destroy(crop);}
        }
        internal static void After()
        {
            if(OfflineAudioTrace(16)!=1)throw new InvalidOperationException("Profile end");
        }
    }
}
