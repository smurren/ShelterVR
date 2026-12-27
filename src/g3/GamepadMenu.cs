using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace ShelterVR.G1B
{
    // Unity already owns the conventional pad. Sample at the first consumer
    // in each Update, sharing the same state with all other stock consumers.
    public static partial class GamepadMenu
    {
        private const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly string[] axes = {"X Axis", "Y Axis", "X Axis 2", "Y Axis 2", "Move Axis"};
        private static readonly float[] raw = new float[5], smooth = new float[5];
        private static bool enabled, focused=true, runtimeReady=true, armed, chordReleased, gameInput, recenter, offline;
        private static int frame=-1, held, pressed, released, direction;
        private static float chordSince=-1, repeatAt;
        private static Component current;
        private static int selection=-1;
        private static bool controllerOwner, lifecycleProof, checkpointMade;
        private static Assembly stockGame;
        private static int worldFrames, gestureKind;
        private static float gestureStart;
        private static bool titleChord,worldChord,returnedChord,pauseChord;
        private static Vector3 proofPosition;
        private static float proofYaw, proofMenuReady, proofSliderValue=-1;
        private static bool proofSliderChanged;
        private static readonly string[] simulatedDevices={ "Isolated simulated gamepad" };
        private static FieldInfo entries, selectable, selected, highlighted, lightable, slider, parts, callback;
        private static MethodInfo activate, useSlider, setSlider, clearHighlights;
        private static FieldInfo visible,alpha;
        private static readonly System.Collections.Generic.List<Component> menus=new System.Collections.Generic.List<Component>();
        private static Vector3 lastMouse;
        private static string[] devices;
        private static int deviceFrame=-1;
        private static int menuFrame=-1;
        private static int proofStage, targetEntry=-1, neutralFrames, proofFrame;
        private static string proofAction;

        internal static void Start(Assembly game,bool synthetic)
        {
            Type menu=game.GetType("MenuBase",true), entry=game.GetType("MenuEntry",true);
            entries=menu.GetField("_entries",Fields);
            visible=menu.GetField("_visible",Fields);
            alpha=menu.GetField("_alpha",Fields);
            selectable=entry.GetField("_selectable",Fields);
            selected=entry.GetField("_selected",Fields);
            highlighted=entry.GetField("_highLighted",Fields);
            lightable=entry.GetField("_lightable",Fields);
            slider=entry.GetField("_slider",Fields);
            parts=entry.GetField("_sliderParts",Fields);
            callback=entry.GetField("_activate",Fields);
            activate=entry.GetMethod("Activate",Fields);
            useSlider=entry.GetMethod("get_UseSlider",Fields);
            setSlider=entry.GetMethod("SetSliderPos",Fields);
            clearHighlights=menu.GetMethod("ClearAllHighlights",Fields);
            stockGame=game;offline=synthetic;
            lifecycleProof=synthetic && Environment.GetEnvironmentVariable("SHELTERVR_G3_FOREST")!="1";
            if(lifecycleProof)ChapterProof.Configure();
            ownerSlot=0;Array.Clear(active,0,active.Length);
            enabled=true;frame=-1;deviceFrame=-1;devices=null;Reset();
        }

        public static string SavePath(string stock)
        {
            string path=Environment.GetEnvironmentVariable("SHELTERVR_G4_SAVE");
            return String.IsNullOrEmpty(path)?stock:path;
        }
        internal static void Stop() { enabled=false; menus.Clear();Reset(); }
        internal static bool Enabled { get { return enabled; } }
        internal static void Focus(bool value) { focused=value; Reset(); }
        internal static void Runtime(bool ready)
        {
            if(runtimeReady!=ready){runtimeReady=ready;Reset();}
        }
        internal static void Context(bool gameplay)
        {
            if(gameInput!=gameplay){gameInput=gameplay;worldFrames=0;Reset();}
        }
        internal static void SceneChanged(){credits=creditExit=false;menus.Clear();Reset();}

        static bool credits,creditExit,creditBack,creditEscape;
        static int creditStart;
        public static void BeginCredits()
        {
            if(!enabled || credits || Application.loadedLevelName!="05_Forest")return;
            credits=true;creditStart=Time.frameCount;
            if(offline)ChapterProof.CaptureRoll();
            Observer.CreditsCamera();
            Context(false);
            Reset();
            Evidence.Write("Final credits panel frame={0}",Time.frameCount);
        }
        // Only the original MouseCamera.Logic Escape test. Let the game
        // own its fades, save reset and return. Latch across focus changes.
        public static bool CreditsCancel(KeyCode key)
        {
            if(!enabled || !credits)return KeyDown(key);
            if(creditExit || !focused || !runtimeReady)return false;
            Sample();
            bool escape=creditEscape || Input.GetKeyDown(key);
            if(!escape && !creditBack)return false;
            creditExit=true;
            Evidence.Write("Final credits exit frame={0} keyboard={1}",Time.frameCount,escape);
            return true;
        }
        // The stock finished scene remains current throughout the final fade.
        // Only its first tick may start Ending, mutually exclusive with Back.
        public static bool BeginFinalFade()
        {
            if(!enabled || !credits)return true;
            if(creditExit)return false;
            creditExit=true;
            Evidence.Write("Final natural fade frame={0}",Time.frameCount);
            return true;
        }
        internal static void Reset()
        {
            Array.Clear(ready,0,ready.Length);
            creditEscape=creditBack=false;pointer=false;
            armed=false;held=pressed=released=direction=0;chordReleased=false;chordSince=-1;recenter=false;
            current=null;selection=-1;targetEntry=-1;menuFrame=-1;repeatAt=0;
            Array.Clear(raw,0,raw.Length);Array.Clear(smooth,0,smooth.Length);
        }
        public static void Visibility(Component owner,bool value)
        {
            if(!enabled)return;
            if((bool)visible.GetValue(owner)!=value){
                if(!menus.Contains(owner))menus.Add(owner);
                Reset();
            }
        }
        internal static bool PanelVisible()
        {
            if(credits)return true;
            bool active=false;
            for(int i=menus.Count-1;i>=0;i--){
                Component menu=menus[i];
                if(!menu || (!(bool)visible.GetValue(menu)&&(float)alpha.GetValue(menu)<=0)){
                    menus.RemoveAt(i);continue;
                }
                active=true;
            }
            return active;
        }
        private static bool Down(int button){return (pressed & (1<<button))!=0;}
        private static bool Held(int button){return (held & (1<<button))!=0;}

        public static string[] Devices()
        {
            if(!enabled)return Input.GetJoystickNames();
            if(offline)return simulatedDevices;
            if(deviceFrame==Time.frameCount && devices!=null)return ownerSlot==0?devices:virtualPad;
            string[] next=Input.GetJoystickNames();
            bool changed=devices==null || devices.Length!=next.Length;
            if(!changed)for(int i=0;i<next.Length;i++)if(next[i]!=devices[i]){changed=true;break;}
            if(changed){
                sonyListed=false;
                for(int j=0;j<next.Length;j++){
                    string name=next[j]??"";
                    if(name.IndexOf("Wireless Controller",StringComparison.OrdinalIgnoreCase)>=0 ||
                       name.IndexOf("DualSense",StringComparison.OrdinalIgnoreCase)>=0 ||
                       name.IndexOf("DualShock",StringComparison.OrdinalIgnoreCase)>=0)sonyListed=true;
                }
                if(ownerSlot==0){Reset();controllerOwner=false;}
            }
            devices=next;deviceFrame=Time.frameCount;
            return ownerSlot==0?devices:virtualPad;
        }
        private static void Sample()
        {
            if(frame==Time.frameCount)return;
            long before=Timeline.Cycles();
            try{SampleCore();}
            finally{InterfaceGui.InputCost(Timeline.Cycles()-before);}
        }
    }
    public sealed partial class Observer {
        [System.Runtime.InteropServices.DllImport("ShelterVRG3",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]
        internal static extern int G4Pads([System.Runtime.InteropServices.Out] int[] data,int count,int active);
    }
    public static partial class GamepadMenu {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        private struct Scalar {
            [System.Runtime.InteropServices.FieldOffset(0)] internal int bits;
            [System.Runtime.InteropServices.FieldOffset(0)] internal float value;
        }
        private static float Decode(int value){Scalar x=new Scalar();x.bits=value;return x.value;}
        private static readonly int[] wire=new int[24];
        private static readonly bool[] ready=new bool[4], active=new bool[4];
#if PAD_FIXTURE
        internal static int fixtureMask=0;
        internal static void FixtureSample(int mask,int index,int value){
            fixtureMask=mask;wire[index]=value;
        }
#endif
        private static int ownerSlot,diagnosticMask=-1,routeChanges,menuEdges;
        private static bool xboxIntent;
        private static bool sonyListed,isolatedXbox,pointer,oldEdgeReset;
        private static int menuButtons;
        private static bool Keyboard(int code){return Input.GetKey((KeyCode)code);}
        // One check at the menu hit-test site. Unity screen and eye UVs
        // both start at bottom left. Let the original code handle all clicks.
        internal static bool Pointer(out Vector3 position)
        {
            position=lastMouse;
            return enabled && focused && runtimeReady && !credits && pointer && !controllerOwner &&
                current!=null && (bool)visible.GetValue(current) && !gameInput &&
                position.x>=0 && position.y>=0 && position.x<Screen.width && position.y<Screen.height;
        }

        private static void Conventional(int mask,ref int buttons)
        {
            bool sony=sonyListed || (mask&3)!=0;
            bool xbox=(mask&8)!=0;
            // Returning to a single Unity name does not establish that the
            // aggregate axes have settled. Rearm and navigate from one report.
            bool isolated=xbox && (!gameInput || sony);
            // A native report can expire before Windows has removed its
            // Unity joystick name. Keep the Xbox route independent of it.
            if(isolatedXbox!=isolated){
                ready[0]=active[0]=false;
                if(ownerSlot==0){armed=false;held=0;chordReleased=false;chordSince=-1;recenter=false;}
                isolatedXbox=isolated;
            }
            // A Sony report and its aggregate Unity mirror must never compete.
            // Keep ordinary single-pad gameplay on its stock Unity path.
            if(sony || isolated){
                buttons=isolated?wire[18]:0;
                for(int j=0;j<5;j++)raw[j]=smooth[j]=isolated?Decode(wire[19+j]):0;
            }
            if(gameInput)buttons&=1023;
            if(!gameInput){
                bool intent=buttons!=0 || Mathf.Abs(raw[0])>.45f || Mathf.Abs(raw[1])>.45f;
                if(Timeline.Recording && intent && !xboxIntent && menuEdges<48){
                    menuEdges++;
                    Evidence.Write("G4B conventional menu frame={0} isolated={1} armed={2} prior={3} hat={4} stick={5} buttons={6}",
                        frame,isolated,armed,ownerSlot,(buttons>>10)&15,
                        Mathf.Abs(raw[0])>.45f || Mathf.Abs(raw[1])>.45f,(buttons&1023)!=0);
                }
                xboxIntent=intent;
            }
            if(mask!=0 || ownerSlot!=0 || sony)Route(mask,ref buttons);
            int signature=mask|(sony?16:0)|(focused?32:0)|(runtimeReady?64:0);
            if(Timeline.Recording && signature!=diagnosticMask && routeChanges<64){
                diagnosticMask=signature;routeChanges++;
                Evidence.Write("G4B routes frame={0} flags={1} devices={2} source={3}",frame,signature,devices.Length,ownerSlot);
            }
        }
        private static readonly string[] virtualPad={"ShelterVR controller"};
        private static bool Routed(int i,int mask)
        {
            if(i==0)return true;
            return (mask&(1<<(i-1)))!=0;
        }
        private static void Route(int mask,ref int buttons)
        {
            // Only a newly deliberate input may take the snapshot. Idle
            // reports and a held stick on a previous owner cannot steal it.
            int pick=ownerSlot;
            if(!Routed(pick,mask)){
                // Discard a stale gesture even when Unity still reports
                // the same pad through its aggregate joystick route.
                pick=0;armed=false;ready[0]=false;
            }
            for(int i=3;i>=0;i--){
                int start=6*(i-1);
                bool valid=Routed(i,mask);
                int bits=i==0?buttons:wire[start];
                if(gameInput)bits&=1023;
                bool deliberate=bits!=0;
                bool neutral=bits==0;
                for(int j=0;j<5;j++){
                    float v=i==0?raw[j]:Decode(wire[start+1+j]);
                    if(Mathf.Abs(v)>.16f)neutral=false;
                    if(Mathf.Abs(v)>.38f)deliberate=true;
                }
                if(!valid || !focused || !runtimeReady)ready[i]=false;
                else if(neutral)ready[i]=true;
                if(ready[i] && deliberate && !active[i] && (pick==ownerSlot || i>0))pick=i;
                active[i]=deliberate;
            }
            if(pick!=ownerSlot){
                oldEdgeReset=true;
                ownerSlot=pick;
                // A previously neutral VR pair can recenter as its first input.
                // The timer never carries over from the old controller.
                held=pressed=released=direction=0;chordReleased=pick==3 && ready[3];chordSince=-1;recenter=false;
                repeatAt=0;
                Evidence.Write("G4B input source={0} frame={1}",pick,frame);
            }
            if(pick==0)return;
            int offset=(pick-1)*6;
            buttons=wire[offset]&(gameInput?1023:16383);
            for(int j=0;j<5;j++)raw[j]=smooth[j]=Decode(wire[offset+1+j]);
        }
        private static void SampleCore()
        {
            frame=Time.frameCount;
            oldEdgeReset=false;
            if(!offline)Devices();
            int old=held, buttons=0;
            if(offline)
            {
                // The isolated route drives the same navigation and rearm
                // logic via ordinary button edges and axis values.
                Array.Clear(raw,0,raw.Length);Array.Clear(smooth,0,smooth.Length);
                if(gestureKind!=0){
                    float now=Time.realtimeSinceStartup;
                    if(now>=gestureStart && now<gestureStart+.8f)buttons=(1<<8)|(1<<9);
                    if(now>=gestureStart+.8f)gestureKind=0;
                }
                else if(credits && ChapterProof.BackAtRoll && frame-creditStart==15001)buttons=1<<1;
                else if(neutralFrames>0)neutralFrames--;
                else if(lifecycleProof && gameInput && ChapterProof.Active && proofAction==null){
                    raw[0]=smooth[0]=ChapterProof.steerX;
                    raw[1]=smooth[1]=ChapterProof.steerY;
                    raw[2]=smooth[2]=ChapterProof.turnAxis;
                    if(ChapterProof.Nurture)raw[3]=smooth[3]=-ChapterProof.turnAxis;
                    raw[4]=smooth[4]=ChapterProof.runAxis;
                }
                else if(!ChapterProof.Active && lifecycleProof && gameInput && worldFrames>=15 && worldFrames<100)raw[1]=smooth[1]=-1f;
                else if(!ChapterProof.Active && lifecycleProof && gameInput && worldFrames>=110 && worldFrames<180)raw[2]=smooth[2]=.5f;
                else if(proofAction!=null){
                    if((frame&3)==0){
                        if(targetEntry>=0 && selection!=targetEntry)raw[1]=selection<targetEntry?1:-1;
                        else if(targetEntry>=0 && proofAction=="sliderLeft")raw[0]=-1;
                        else if(targetEntry>=0 && proofAction=="sliderRight")raw[0]=1;
                        else if(targetEntry>=0)buttons=1;
                        else if(proofAction=="pause")buttons=1<<7;
                        else if(proofAction=="cancel")buttons=1<<1;
                    }else raw[1]=0;
                }
            }
            else
            {
                for(int i=0;i<10;i++)if(Input.GetKey((KeyCode)(330+i)))buttons|=1<<i;
                for(int i=0;i<axes.Length;i++){raw[i]=Input.GetAxisRaw(axes[i]);smooth[i]=Input.GetAxis(axes[i]);}
#if PAD_FIXTURE
                int mask=fixtureMask;
#else
                // Ask for the independent Xbox state only in menus or a
                // mixed setup. Native also sees newly arriving Sony reports.
                int mask=Observer.G4Pads(wire,wire.Length,focused&&runtimeReady?(!gameInput||sonyListed?3:1):0);
#endif
                Conventional(mask,ref buttons);
                if(!gameInput){
                    Vector3 mouse=Input.mousePosition;
                    if((mouse-lastMouse).sqrMagnitude>0 || Input.GetMouseButtonDown(0)){
                        controllerOwner=false;pointer=true;
                    }
                    lastMouse=mouse;
                }
            }
            if(offline && lifecycleProof && !ChapterProof.Active){
                // Replay the guarded actor/menu proof through all three
                // normalized slots. No native acquisition in this branch.
                int slot=worldFrames==0 ? 1 : worldFrames<100 ? 2 : 3;
                int offset=(slot-1)*6;
                wire[offset]=buttons;
                for(int j=0;j<5;j++){
                    Scalar s=new Scalar();s.value=raw[j];wire[offset+j+1]=s.bits;
                }
                for(int j=0;j<5;j++)raw[j]=smooth[j]=0;
                buttons=0;
                Route(1<<(slot-1),ref buttons);
            }
            if(oldEdgeReset)old=0;
            bool quiet=buttons==0;
            for(int i=0;i<raw.Length;i++)quiet=quiet && Mathf.Abs(raw[i])<.18f;
            if(!focused||!runtimeReady)armed=false;
            if(!offline && LaunchFocus.Startup!=null)
                LaunchFocus.Startup.Pad(devices.Length,focused,runtimeReady,armed,quiet,controllerOwner);
            if(!armed){
                if(focused && runtimeReady && quiet)armed=true;
                held=pressed=released=0;
                Array.Clear(raw,0,raw.Length);Array.Clear(smooth,0,smooth.Length);
                return;
            }
            held=buttons;pressed=buttons&~old;released=old&~buttons;
            // BaseCamera polls in FixedUpdate. Carry a tap across updates
            // without a physics tick, clearing any pending tap on reset.
            if(credits && Down(1)){
                creditBack=true;
            }
            if(pressed!=0 || Mathf.Abs(raw[0])>.45f || Mathf.Abs(raw[1])>.45f){controllerOwner=true;pointer=false;}
            bool l=Held(8),r=Held(9);
            if(!l&&!r)chordReleased=true;
            if(chordReleased&&l&&r){
                if(chordSince<0)chordSince=Time.realtimeSinceStartup;
                if(Time.realtimeSinceStartup-chordSince>=.65f){recenter=true;chordReleased=false;}
            }else chordSince=-1;
        }

        internal static bool Recenter()
        {
            if(!enabled)return false;
            Sample();
            if(credits && focused && runtimeReady && Input.GetKeyDown((KeyCode)27))creditEscape=true;
            bool result=recenter;recenter=false;
            if(result){
                Evidence.Write("G4 gamepad recenter request frame={0}",Time.frameCount);
                if(gestureKind==1)titleChord=true;
                if(gestureKind==2)worldChord=true;
                if(gestureKind==3)returnedChord=true;
                if(gestureKind==4)pauseChord=true;
            }
            return result;
        }
        private static int AxisIndex(string name)
        {
            for(int i=0;i<axes.Length;i++)if(axes[i]==name)return i;
            return -1;
        }
        public static float AxisRaw(string name)
        {
            int i=enabled?AxisIndex(name):-1;if(i<0)return Input.GetAxisRaw(name);
            Sample();return gameInput&&armed?raw[i]:0;
        }
        public static float Axis(string name)
        {
            int i=enabled?AxisIndex(name):-1;if(i<0)return Input.GetAxis(name);
            Sample();return gameInput&&armed?smooth[i]:0;
        }
        private static bool Read(KeyCode key,int kind)
        {
            int i=(int)key-330;
            if(!enabled || i<0 || i>=10)
                return kind==0?Input.GetKey(key):kind==1?Input.GetKeyDown(key):Input.GetKeyUp(key);
            Sample();
            if(!armed || (!gameInput && (!(i==6||i==7) || current==null || current.GetType().Name!="PauseMenu")) || ((i==8||i==9)&&Held(8)&&Held(9)))return false;
            int bits=kind==0?held:kind==1?pressed:released;
            return (bits&(1<<i))!=0;
        }
        public static bool Key(KeyCode code){return Read(code,0);}
        public static bool KeyDown(KeyCode code){return Read(code,1);}
        public static bool KeyUp(KeyCode code){return Read(code,2);}
        public static bool ControlsCancel(KeyCode code)
        {
            if(enabled){Sample();if(Down(1))return true;}
            return KeyDown(code);
        }

        private static bool Eligible(object e)
        {
            return e!=null && (bool)selectable.GetValue(e) && !(bool)highlighted.GetValue(e);
        }
        private static string ActionName(object e)
        {
            Delegate d=callback.GetValue(e) as Delegate;
            return d==null?"":d.Method.Name;
        }
        private static int Next(IList list,int from,int step)
        {
            for(int i=0;i<list.Count;i++){
                from=(from+step+list.Count)%list.Count;
                if(Eligible(list[from]))return from;
            }
            return -1;
        }
        public static bool Navigate(Component owner)
        {
            if(!enabled)return false;
            IList list=(IList)entries.GetValue(owner);
            if(list==null||list.Count==0)return false;
            if(current!=owner){
                // Observe the stock menu without changing availability or order.
                if(lifecycleProof && owner.GetType().Name=="MainMenu"){
                    foreach(object entryItem in list)if(ActionName(entryItem)=="Content"){
                        Evidence.Write("G5 stock Content present");
                        break;
                    }
                }
                current=owner;selection=Next(list,-1,1);targetEntry=-1;
                armed=false;pressed=held=0;neutralFrames=4;repeatAt=0;
                if(lifecycleProof){proofAction=null;proofMenuReady=Time.realtimeSinceStartup+1.4f;}
                Evidence.Write("G4 active menu {0} entries={1}",owner.GetType().Name,list.Count);
            }
            if(lifecycleProof)ProofMenu(owner,list);
            Sample();
            if(!focused||!runtimeReady)return false;
            if(menuFrame==frame)return controllerOwner||offline;
            menuFrame=frame;
            // Keyboard arrows 273..276 and Return/keypad Enter. Escape stays
            // with each stock menu, including pause and controls capture.
            int keys=0;
            if(!offline){
                if(Keyboard(273))keys|=1;
                if(Keyboard(275))keys|=2;
                if(Keyboard(274))keys|=4;
                if(Keyboard(276))keys|=8;
                if(Keyboard(13)||Keyboard(271))keys|=16;
            }
            // Preserve the key latch through a callback that rebuilds its
            // own menu. KeyDown also rejects Return held across a scene.
            int edge=keys&~menuButtons;menuButtons=keys;
            if(!offline && (edge&16)!=0 && !Input.GetKeyDown((KeyCode)13) && !Input.GetKeyDown((KeyCode)271))edge&=15;
            if(edge!=0){controllerOwner=true;pointer=false;}
            if(!controllerOwner&&!offline){direction=0;repeatAt=0;return false;}
            int nav=keys&15;
            if(nav==0)nav=(held>>10)&15;
            int step=nav!=0?((nav>>2)&1)-(nav&1):raw[1]>.45f?1:raw[1]<-.45f?-1:0;
            int horizontal=nav!=0?((nav>>1)&1)-((nav>>3)&1):raw[0]>.6f?1:raw[0]<-.6f?-1:0;
            if(!offline && LaunchFocus.Startup!=null && (step!=0 || pressed!=0 || edge!=0)){
                LaunchFocus.Startup.Record("first navigation",false);
                LaunchFocus.Startup=null;
            }
            if(step==0)direction=0;
            else if(step!=direction || Time.realtimeSinceStartup>=repeatAt){
                selection=Next(list,selection,step);
                repeatAt=Time.realtimeSinceStartup+(step==direction?.12f:.33f);
                direction=step;
            }
            if(selection<0||selection>=list.Count||!Eligible(list[selection]))selection=Next(list,-1,1);
            for(int i=0;i<list.Count;i++)selected.SetValue(list[i],i==selection);
            if(selection<0)return true;
            object item=list[selection];
            if(Down(1)){
                for(int i=0;i<list.Count;i++)if(Eligible(list[i]) &&
                    (ActionName(list[i])=="Return"||ActionName(list[i])=="Resume")){item=list[i];Fire(owner,item);return true;}
            }
            if((bool)useSlider.Invoke(item,null)){
                if(step==0 && horizontal!=0 && Time.realtimeSinceStartup>=repeatAt){
                    float increment=1f/Mathf.Max(10,(int)parts.GetValue(item));
                    if((int)parts.GetValue(item)>1)increment=1f/(int)parts.GetValue(item);
                    setSlider.Invoke(item,new object[]{(float)slider.GetValue(item)+(horizontal>0?increment:-increment)});
                    repeatAt=Time.realtimeSinceStartup+.16f;
                }
            }else if(Down(0)||(edge&16)!=0)Fire(owner,item);
            return true;
        }

        private static void Fire(Component menu,object entry)
        {
            string action=ActionName(entry);
            Evidence.Write("G4 activate {0}.{1}",menu.GetType().Name,action);
            activate.Invoke(entry,new object[]{menu});
            if((bool)lightable.GetValue(entry)){clearHighlights.Invoke(menu,null);highlighted.SetValue(entry,true);}
            if(lifecycleProof) { proofStage++;proofAction=null;targetEntry=-1;proofFrame=frame; }
            Reset();
        }
        // Explicit synthetic route. Actual stock callbacks remain responsible
        // for menu changes, saves, loading and exit.
        private static void ProofMenu(Component owner,IList list)
        {
            string type=owner.GetType().Name, action=null;
            if(gestureKind!=0 || Time.realtimeSinceStartup<proofMenuReady)return;
            if(ChapterProof.Active)action=ChapterProof.Action(type,proofStage);
            else if(type=="MainMenu"){
                if(proofStage==0){
                    if(!titleChord){Gesture(1);return;}
                    action="Settings";
                }
                if(proofStage==2)action="NewGame";
                if(proofStage==5){
                    if(!returnedChord){Gesture(3);return;}
                    action="Continue";
                }
                if(proofStage==7)action="Exit";
            }
            if(type=="SettingsMenu"&&proofStage==1){
                if(!proofSliderChanged){
                    if(list.Count<2 || !(bool)useSlider.Invoke(list[1],null))throw new InvalidOperationException("Stock music slider unavailable");
                    float value=(float)slider.GetValue(list[1]);
                    if(proofSliderValue<0)proofSliderValue=value;
                    if(Mathf.Abs(value-proofSliderValue)>.01f){
                        proofSliderChanged=true;
                        Evidence.Write("G4 private music slider {0:R}->{1:R}",proofSliderValue,value);
                    }else{
                        proofAction=proofSliderValue>.5f?"sliderLeft":"sliderRight";targetEntry=1;return;
                    }
                }
                proofAction="cancel";targetEntry=-1;return;
            }
            if(!ChapterProof.Active && type=="PauseMenu"){
                if(proofStage==3){
                    if(!pauseChord){Gesture(4);return;}
                    action="Resume";
                }
                if(proofStage==4||proofStage==6)action="Exit";
            }
            if(action==null)return;
            for(int i=0;i<list.Count;i++)if(Eligible(list[i])&&ActionName(list[i])==action){
                proofAction=action;targetEntry=i;return;
            }
        }
        private static void Gesture(int kind)
        {
            if(!runtimeReady||!armed||gestureKind!=0)return;
            gestureKind=kind;gestureStart=Time.realtimeSinceStartup+.15f;
            proofAction=null;targetEntry=-1;
        }
        // Private checkpoint only. Use the same post-catch coroutine in
        // the owner preview and the guarded proof, never a fabricated scene.
        internal static IEnumerator CreditsPreview()
        {
            Type type=stockGame.GetType("Bird",true);
            MonoBehaviour bird=(MonoBehaviour)type.GetMethod("get_Get",Fields).Invoke(null,null);
            float start=Time.realtimeSinceStartup;
            while(bird && (offline?!ChapterProof.Finished:Time.realtimeSinceStartup-start<4f))yield return null;
            if(!bird || !enabled || credits || Application.loadedLevelName!="05_Forest")yield break;
            bird.StartCoroutine((IEnumerator)type.GetMethod("WaitForCreditsScene",Fields).Invoke(bird,null));
            Evidence.Write("Final private bird sequence frame={0}",Time.frameCount);
        }

        internal static void ProofWorld(Transform player,Camera camera)
        {
            if(!lifecycleProof)return;
            if(ChapterProof.Active){
                if(ChapterProof.Nurture && !worldChord){Gesture(2);return;}
                if(ChapterProof.Finished && !ChapterProof.Ending){proofAction="pause";targetEntry=-1;}
                return;
            }
            ++worldFrames;
            if(worldFrames==1){proofPosition=player.position;proofYaw=Timeline.Heading(camera.transform.forward);}
            if(worldFrames==220){
                float distance=Vector3.Distance(player.position,proofPosition);
                float turn=Mathf.Abs(Mathf.DeltaAngle(proofYaw,Timeline.Heading(camera.transform.forward)));
                Evidence.Write("G4 synthetic gameplay stage={0} distance={1:R} turn={2:R}",proofStage,distance,turn);
                if(distance<.05f || turn<2f)throw new InvalidOperationException("Stock synthetic movement or turn did not advance");
            }
            if(worldFrames<220 || Time.frameCount-proofFrame<220)return;
            if(!checkpointMade){
                // The opening forest has no Continue entry. Use the next stock chapter.
                // Generate a private Continue fixture using the real save API.
                Type save=stockGame.GetType("SaveManager",true);
                object owner=save.GetMethod("get_Get",Fields).Invoke(null,null);
                save.GetMethod("Save",Fields).Invoke(owner,new object[]{"02_Fire_01"});
                checkpointMade=true;
                Evidence.Write("G4 private checkpoint generated by stock SaveManager.Save");
            }
            if(!worldChord){Gesture(2);return;}
            if(gestureKind==0 && (proofStage==3||proofStage==4||proofStage==6)){
                proofAction="pause";targetEntry=-1;
            }
        }
    }
}
