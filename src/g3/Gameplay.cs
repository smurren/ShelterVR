using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    public sealed partial class Observer
    {
        private const string Library = "ShelterVRG3";
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int G3Arm(int token, int command, int frame, int left, int right, int width, int height);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int G3Finish(int token, [Out] float[] data, int length);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int G3Stop();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern IntPtr G3Failure();

        private const float UnitsPerMeter = 2f;
        private const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static;
        private readonly float[] data = new float[33];
        private readonly RenderTexture[] eyes = new RenderTexture[4];
        private readonly int[] ids = new int[4];
        private int bank;
        private enum Phase { Idle, Before, Reduced, After, Complete, Cancelled }
        private Phase phase;
        private float phaseSince;
        private bool f7, occlusionTest, motionControl;
        private float[] diagnosticDistances;
        private Transform playerGraphics;
        private EyeTiming eyeTiming;
        private ViewProbe viewProbe;
        private LaunchFocus launchFocus;
        private bool offlineDesktop, motionProof, earlyBatch, nativeVisibility;
        private int offlineStudyFrame = -1;
        private int offlineStudyTicks;
        private float offlineStudyTime;
        private int token = 0x300000, fixedCount, pairs;
        private Camera main, eye;
        private float[] layerDistances;
        private NightCover nightCover;

        private void ReleaseNightCover()
        {
            if(nightCover==null)return;
            nightCover.Restore();
            nightCover=null;
        }
        private Behaviour player, orbit;
        private AudioListener listener;
        private DesktopTiming desktop;
        private Assembly game;
        private MethodInfo paused;
        private FieldInfo loading, locked, fullyLocked, angle;
        private VisualReadiness visual;
        private VisibilityAudit audit;
        private long updateStamp;
        private string run, status;
        private bool stopped, initialized, attached, recenter, suspended, unfocused;
        private bool f3, f8;
        private ForestStart forest;
        private int resolution, generation;

        private void ConfigureCapture(Assembly assembly)
        {
            run = Environment.GetEnvironmentVariable("SHELTERVR_G3_RUN");
            if (String.IsNullOrEmpty(run)) { stopped = true; return; }
            game = assembly;
            offlineDesktop = Environment.GetEnvironmentVariable("SHELTERVR_OFFLINE") == "1";
            if (offlineDesktop)
            {
                if (Environment.GetEnvironmentVariable("SHELTERVR_G3_MESH_PROOF") != "1" ||
                    (Environment.GetEnvironmentVariable("SHELTERVR_G3_FOREST") != "1" && Environment.GetEnvironmentVariable("SHELTERVR_G4")!="1") ||
                    !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHELTERVR_G3_PLUGIN")) ||
                    !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHELTERVR_G3_LOADER")))
                    throw new InvalidOperationException("Offline desktop isolation");
                Application.runInBackground = true;
                if(Environment.GetEnvironmentVariable("SHELTERVR_SILENT_MIXER")!="1")
                {
                    AudioListener.volume = 0f;
                    Evidence.Write("offline desktop proof: background enabled, audio volume zero");
                }
                else Evidence.Write("offline desktop proof: stock FMOD no-sound output, normal mixing volume");
            }
            else if (Environment.GetEnvironmentVariable("SHELTERVR_G3_FOCUS") == "observe") launchFocus = new LaunchFocus();
            if (Environment.GetEnvironmentVariable("SHELTERVR_G3_FOREST") == "1")
                forest = new ForestStart(game, run);
            interfaceMode = Environment.GetEnvironmentVariable("SHELTERVR_G4")=="1";
            offlineLife=interfaceMode && offlineDesktop;
            introProof=offlineLife && Environment.GetEnvironmentVariable("SHELTERVR_G4_INTRO_TEST")=="1";
            skipUiReplay=introProof && Environment.GetEnvironmentVariable("SHELTERVR_G4_SKIP_UI")=="1";
            skipPanelDraw=offlineLife && Environment.GetEnvironmentVariable("SHELTERVR_G4_SKIP_PANEL")=="1";
            if(interfaceMode){interfaceObserver=this;GamepadMenu.Start(game,offlineLife);GamepadMenu.Runtime(false);}
            nativeVisibility = (!offlineDesktop || offlineLife) && (forest != null || interfaceMode) &&
                Environment.GetEnvironmentVariable("SHELTERVR_G3_NATIVE_VISIBILITY")=="1";
            motionControl = forest != null && Environment.GetEnvironmentVariable("SHELTERVR_G3_MOTION_CONTROL") == "1";
            visual = new VisualReadiness(game);
            paused = game.GetType("MenuBase", true).GetMethod("get_Paused", Fields);
            loading = game.GetType("SaveManager", true).GetField("_loadingLevel", Fields);
            Type cameraType = game.GetType("MouseCamera", true);
            locked = cameraType.GetField("_locked", Fields);
            fullyLocked = cameraType.GetField("_fullyLocked", Fields);
            angle = cameraType.GetField("_angle", Fields);
            resolution = Int32.Parse(Environment.GetEnvironmentVariable("SHELTERVR_G3_SCALE"));
            if (resolution < 50 || resolution > 100) throw new InvalidOperationException("Invalid eye scale");
            Evidence.Write("G3 awaiting 01_Forest scalePercent={0} unitsPerMeter={1}", resolution, UnitsPerMeter);
            StartCoroutine(TrackedFrames());
        }

        private void OnApplicationFocus(bool focus)
        {
            unfocused = !focus;
            if(interfaceMode)GamepadMenu.Focus(focus);
            if (!stopped) Evidence.Write("Unity focus frame={0} active={1}", Time.frameCount, focus);
        }
        private void OnLevelWasLoaded(int level)
        {
            if(interfaceMode) {
                if(stopped)return;
                DetachWorld();
                loadPending=departing=false;loadedFrame=Time.frameCount;
                if(initialized)interfaceReset=true;
                earlyBatch=false;
                GamepadMenu.Context(false);GamepadMenu.SceneChanged();
                if(Application.loadedLevelName.StartsWith("Menu_"))panelCenter=true;
            }
            if(cubViews!=null){ cubViews.Finish(); cubViews=null; }
            LoopTrace.WindOwner(null);
            if ((!interfaceMode && forest == null) || stopped) return;
            try
            {
                if(interfaceMode && initialized)StartLoading("loaded "+Application.loadedLevelName);
                if(forest!=null)forest.Place();
                if (launchFocus != null && level == 6) launchFocus.Record("forest loaded", false);

                if (level==6 && (interfaceMode || forest!=null && forest.Stage=="waiting for stock gameplay") &&
                    !earlyBatch && (nativeVisibility || (offlineDesktop && (Environment.GetEnvironmentVariable("SHELTERVR_MESH_STUDY")=="VisibilityEarly" ||
                    Environment.GetEnvironmentVariable("SHELTERVR_MOTION")=="IdealEarlyOff" ||
                    Environment.GetEnvironmentVariable("SHELTERVR_MOTION")=="IdealEarlyOn" ||
                    MotionProof.UsesEarlyBatch(Environment.GetEnvironmentVariable("SHELTERVR_MOTION"))))))
                {
                    Evidence.Write("visibility early batch frame={0}",Time.frameCount);
                    ForestBatch.ApplyForest();
                    earlyBatch=true;
                }
            }
            catch (Exception ex) { FailStereo(ex); }
        }
        private CubTrace cubTrace;
        private CubViews cubViews;
        private void FixedUpdate()
        {
            fixedCount++;
            if(cubViews!=null)cubViews.BeforeTick(fixedCount);
            if (motionProof) MotionProof.Step(fixedCount);
            if (!stopped && main && player)
            {
                Vector3 cameraPosition = main.transform.position;
                Vector3 playerPosition = player.transform.position;
                float yaw = Timeline.Heading(main.transform.forward);
                anchor.BeforeTick(fixedCount, cameraPosition, playerPosition, yaw);
                Timeline.Fixed(fixedCount, cameraPosition, playerPosition, yaw);
            }
        }
        private void LateUpdate()
        {
            if (!stopped && main) Timeline.Late();
        }
        private void TickCapture()
        {
            if (stopped) return;
            if (launchFocus != null)
            {
                try { launchFocus.Observe(); if (pairs == 0 && panelPairs<5400) launchFocus.Pointer();else LaunchFocus.Startup=null; }
                catch (Exception error)
                {
                    Evidence.Write("launch focus unavailable {0}", error.Message);
                    launchFocus = null;
                }
            }
            if(interfaceMode){
                bool pad=GamepadMenu.Recenter();
                if(pad || Input.GetKeyDown(KeyCode.F3)){ if(inPanel)panelCenter=true;else recenter=true; }
                if(Input.GetKeyDown(KeyCode.F8)){StopStereo("F8 desktop return");return;}
            }
            updateStamp = Timeline.Now();
            if (main) Timeline.Update();
            if (!interfaceMode && f8 && Input.GetKeyDown(KeyCode.F8))
            {
                Cue(330, 1);
                StopStereo("F8 desktop return", true);
                return;
            }
            if (!interfaceMode && initialized && !stopped && !suspended && f3 && Input.GetKeyDown(KeyCode.F3)) recenter = true;
            if (!initialized || stopped || !desktop || suspended || unfocused) return;
            if (interfaceMode && !Timeline.Recording) return;
            bool changed = false;
            if (f4 && tint && Input.GetKeyDown(KeyCode.F4)) { showTint = !showTint; changed = true; }
            if (!motionControl && resolution == 100 && pairs > 0 && phase == Phase.Idle)
            {
                if (f5 && Input.GetKeyDown(KeyCode.F5)) StartComparison();
                else if (f7 && Input.GetKeyDown(KeyCode.F7))
                {
                    occlusionTest = true;
                    Evidence.Write("F7 full size occlusion main={0} eye={1}", main.useOcclusionCulling, eye.useOcclusionCulling);
                    SetPhase(Phase.Before);
                }
            }
            if (f6 && Input.GetKeyDown(KeyCode.F6)) { interpolate = !interpolate; changed = true; }
            if (changed) ShowModes();
        }

        private void OnGUI()
        {
            if ((!interfaceMode || stopped) && status != null) GUI.Label(new Rect(12, 12, 750, 40), status);
        }

        private IEnumerator TrackedFrames()
        {
            WaitForEndOfFrame end = new WaitForEndOfFrame();
            while (!stopped)
            {
                yield return end;
                if (stopped) yield break;
                try
                {
                    if (motionProof && Encounter.Active)
                    {
                        if (Encounter.Frame(fixedCount))
                        {
                            Evidence.Write("encounter finished");
                            if(cubTrace!=null)cubTrace.Finish(run);
                            StopStereo("desktop motion proof complete"); Application.Quit();
                        }
                        else if (!Encounter.Scripted) Frame();
                        continue;
                    }
                    Frame();
                    if (motionProof && initialized && !stopped && MotionProof.Complete(fixedCount, pairs))
                    {
                        if(cubTrace!=null)cubTrace.Finish(run);
                        StopStereo("desktop motion proof complete");
                        Application.Quit();
                    }
                }
                catch (Exception ex) { FailStereo(ex); }
            }
        }

        private void FailStereo(Exception error)
        {
            string stage = forest != null && forest.Stage != "ready" ? "forest " + forest.Stage :
                (initialized ? "stereo" : "activation");
            Exception cause = error.GetBaseException();
            // The shared observer truncates each log line at 512 characters.
            string detail = error.ToString();
            for (int i = 0; i < detail.Length; i += 420)
                Evidence.Write("G3 exception part {0}: {1}", i / 420 + 1,
                    detail.Substring(i, Math.Min(420, detail.Length - i)));
            StopStereo("failure " + stage + " " + cause.GetType().Name + ": " + cause.Message);
            if (offlineDesktop) Application.Quit();
        }

        private void CheckKeys()
        {
            Type save = game.GetType("SaveManager", true);
            FieldInfo buttons = save.GetField("_buttons", Fields);
            FieldInfo key = game.GetType("ShelterButton", true).GetField("_keyCode", Fields);
            int count = 0;
            bool conflict3 = false, conflict8 = false, conflict4 = false, conflict5 = false, conflict6 = false, conflict7 = false;
            foreach (UnityObject manager in UnityObject.FindObjectsOfType(save))
            {
                Behaviour active = manager as Behaviour;
                if (!active || !active.enabled) continue;
                Array bindings = buttons.GetValue(manager) as Array;
                if (bindings == null || bindings.Length == 0) return;
                foreach (object action in bindings)
                {
                    if (action == null) return;
                    KeyCode code = (KeyCode)key.GetValue(action);
                    if (code == KeyCode.F3) conflict3 = true;
                    if (code == KeyCode.F4) conflict4 = true;
                    if (code == KeyCode.F5) conflict5 = true;
                    if (code == KeyCode.F6) conflict6 = true;
                    if (code == KeyCode.F7) conflict7 = true;
                    if (code == KeyCode.F8) conflict8 = true;
                    count++;
                }
            }
            f3 = count > 0 && !conflict3;
            f4 = count > 0 && !conflict4;
            f5 = count > 0 && !conflict5;
            f6 = count > 0 && !conflict6;
            f7 = !nativeVisibility && forest != null && count > 0 && !conflict7;
            f8 = count > 0 && !conflict8;
            Evidence.Write("stock bindings={0} recenterF3={1} desktopF8={2} resolutionF5={3} occlusionF7={4}", count, f3, f8, f5, f7);
        }

        private bool Paused()
        {
            return (!offlineDesktop && unfocused) || Time.timeScale <= 0f || (bool)loading.GetValue(null) ||
                (bool)paused.Invoke(null, null) || (bool)locked.GetValue(orbit) || (bool)fullyLocked.GetValue(orbit);
        }

        private bool GameplayScene()
        {
            string scene=Application.loadedLevelName;
            if(scene=="01_Forest")return true;
            if(!interfaceMode)return false;
            return scene=="Nurture" ||
                (scene.Length>3 && scene[0]=='0' && scene[1]>='2' && scene[1]<='5' && scene[2]=='_');
        }

        private void FindScene()
        {
            if (forest != null) forest.Enter();
            if (!ready || !GameplayScene() || (!offlineDesktop && unfocused) || (bool)loading.GetValue(null)) return;
            Camera stock = Camera.main;
            bool earlyWorld=interfaceMode && forest==null;
            if (!stock || !stock.enabled || !stock.gameObject.active ||
                (earlyWorld?Time.frameCount<=loadedFrame:Identity(stock)!=recordedMain) || stock.targetTexture || stock.orthographic) return;
            Behaviour found = null;
            foreach (UnityObject item in UnityObject.FindObjectsOfType(playerType))
            {
                Behaviour candidate = item as Behaviour;
                if (!candidate || !candidate.enabled) continue;
                Behaviour script = playerCamera.GetValue(candidate) as Behaviour;
                if (!script || script.camera != stock) continue;
                if (found) throw new InvalidOperationException("Multiple camera owners");
                found = candidate;
                orbit = script;
            }
            if (!found || (!earlyWorld && Paused())) return;
            VisualReadiness.Snapshot snapshot = visual.Sample();
            if (!snapshot.ManagerActive || snapshot.LoadingManagers>0 || (!earlyWorld && (snapshot.Opacity!=0 ||
                snapshot.FadingToColor || snapshot.IgnoreFrame || snapshot.Delay>0 || snapshot.MenuAlpha>0))) return;
            string study = offlineDesktop ? Environment.GetEnvironmentVariable("SHELTERVR_MESH_STUDY") : null;
            if (study == "Verify" || study == "VerifyExpanded")
            {
                int frames;
                if (!Int32.TryParse(Environment.GetEnvironmentVariable("SHELTERVR_MESH_ADVANCE"), out frames) ||
                    frames < 0 || frames > 240) throw new InvalidOperationException("Invalid study progression");
                if (offlineStudyFrame < 0)
                {
                    offlineStudyFrame = Time.frameCount;
                    offlineStudyTicks = fixedCount;
                    offlineStudyTime = Time.time;
                }
                if (Time.frameCount - offlineStudyFrame < frames) return;
                Evidence.Write("study stock progression frames={0} fixed={1} time={2:R}",
                    Time.frameCount-offlineStudyFrame,fixedCount-offlineStudyTicks,Time.time-offlineStudyTime);
            }
            if (launchFocus != null) launchFocus.Record("gameplay ready", true);
            snapshot.Record(earlyWorld?"stereo-ready":"flat");
            if(earlyWorld)Evidence.Write("G4 camera ready frame={0} qpc={1} locked={2} fullyLocked={3}",
                Time.frameCount,Timeline.Now(),locked.GetValue(orbit),fullyLocked.GetValue(orbit));
            if (UnityObject.FindObjectsOfType(effectsType).Length != 0 ||
                SystemInfo.graphicsDeviceVersion.IndexOf("OpenGL", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidOperationException("Expected accepted bare OpenGL camera");
            listener = stock.GetComponent(typeof(AudioListener)) as AudioListener;
            if (!listener || !listener.enabled) throw new InvalidOperationException("Listener missing");
            if (forest != null) {forest.Verify(found); if(interfaceMode)forest=null;}
            main = stock;
            player = found;
            playerGraphics = player.transform.Find("_graphics");
            if(interfaceMode && Application.loadedLevelName=="01_Forest")RecordIntroArtwork();
            Evidence.Write("player render child={0}", Identity(playerGraphics));
            CheckKeys();
            FindTint();
            if (player.rigidbody) Evidence.Write("player rigidbody interpolation={0}", player.rigidbody.interpolation);
            desktop = (DesktopTiming)main.gameObject.AddComponent(typeof(DesktopTiming));
            if(interfaceMode)desktop.interfaceOwner=this;
            status = "G3   Gameplay ready. Starting VR.";
            Evidence.Write("flat frame={0} camera={1} player={2} listener={3} distance={4:R} near={5} far={6} path={7}",
                Time.frameCount, Identity(main), Identity(player), Identity(listener),
                Vector3.Distance(main.transform.position, player.transform.position), main.nearClipPlane, main.farClipPlane,
                main.actualRenderingPath);
            Collider body = game.GetType("PlayerPhysics").GetField("_kinematicCollider", Fields).GetValue(player) as Collider;
            if (body) Evidence.Write("player collider size={0}", body.bounds.size);
            Settings();
            if (offlineDesktop)
            {
                if (QualitySettings.GetQualityLevel() != 5) QualitySettings.SetQualityLevel(5);
                if(Environment.GetEnvironmentVariable("SHELTERVR_SILENT_MIXER")!="1") AudioListener.volume = 0f;
                Settings();
            }
            if ((!interfaceMode || offlineLife && !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHELTERVR_MOTION"))) && Environment.GetEnvironmentVariable("SHELTERVR_G3_MESH_PROOF") == "1")
            {
                if ((!interfaceMode && forest == null) || resolution != 100 || attached || (!interfaceMode && initialized))
                    throw new InvalidOperationException("Expected private desktop forest proof");
                string motion = offlineDesktop ? Environment.GetEnvironmentVariable("SHELTERVR_MOTION") : null;
                if (!String.IsNullOrEmpty(motion))
                {
                    motionProof = true;
                    MotionProof.Begin(motion, fixedCount, game);
                    if(Environment.GetEnvironmentVariable("SHELTERVR_TRACE_CUBS")=="1")cubTrace=new CubTrace(game);
                    return;
                }
                try
                {
                    MeshProof.Run(main, tint, run, game);
                    Evidence.Write("mesh proof complete");
                }
                catch (Exception error) { Evidence.Write("mesh proof failed {0}", error); }
                finally
                {
                    StopStereo("desktop mesh proof finished");
                    if (offlineDesktop && (Environment.GetEnvironmentVariable("SHELTERVR_MESH_WALLS") == "1" ||
                        study == "Verify" || study == "VerifyExpanded" || study=="VisibilityCombine" || study=="VisibilityEarly"))
                        StartCoroutine(VerifyWallProofContinuation());
                    else Application.Quit();
                }
            }
        }

        private IEnumerator VerifyWallProofContinuation()
        {
            // The wall-only fixture resumes ordinary stock Update and physics
            // after retiring the proof camera, without any native VR path.
            int frame = Time.frameCount, ticks = fixedCount;
            float time = Time.time;
            for (int i = 0; i < 60; ++i) yield return null;
            bool ok = main && player && orbit && listener && Camera.main == main && main.enabled &&
                listener.enabled && !main.targetTexture && playerCamera.GetValue(player) as Behaviour == orbit &&
                Application.loadedLevelName == "01_Forest" && !attached && !initialized &&
                Time.frameCount > frame && Time.time > time && fixedCount > ticks;
            string study=Environment.GetEnvironmentVariable("SHELTERVR_MESH_STUDY");
            if(study=="Verify"||study=="VerifyExpanded")
                ok=MeshProof.VerifyStudyContinuation()&&ok;
            Evidence.Write("wall proof ordinary frames {0} frames={1} fixed={2} gameDelta={3:R}",
                ok ? "passed" : "failed", Time.frameCount-frame, fixedCount-ticks, Time.time-time);
            Application.Quit();
        }

        private void RecordIntroArtwork()
        {
            // The introductory credits are ordinary stock tutorial textures.
            // Resolve their identities once, without changing their behavior.
            Type trigger=game.GetType("TutorialTrigger",true);
            FieldInfo tutorial=trigger.GetField("_tutorial",Fields);
            FieldInfo texture=game.GetType("Tutorial",true).GetField("_tutorialTexture",Fields);
            var credits=new System.Collections.Generic.List<int>();
            int prompts=0;
            foreach(UnityObject item in UnityObject.FindObjectsOfType(trigger)){
                Component actor=item as Component;
                object entry=tutorial.GetValue(actor);
                Texture image=entry==null?null:texture.GetValue(entry) as Texture;
                if(image && actor.name.StartsWith("Credits",StringComparison.Ordinal)){
                    credits.Add(image.GetInstanceID());
                    if(introProof && actor.name=="Credits01")introCredit=entry;
                }else if(introProof && image && image.name=="Anvisning 1")introPrompt=entry;
                if(offlineLife && !motionProof)Evidence.Write("G4 stock prompt trigger={0} texture={1} pos={2}",actor.name,image?image.name:"missing",actor.transform.position);
                prompts++;
            }
            InterfaceGui.SetCredits(credits.ToArray());
            Evidence.Write("G4 stock tutorial triggers={0} credits={1}",prompts,credits.Count);
        }

        private void Settings()
        {
            Evidence.Write("frame={0} target={1} capture={2} vsync={3} fixed={4:R} timeScale={5} quality={6} AA={7} color={8}",
                Time.frameCount, Application.targetFrameRate, Time.captureFramerate, QualitySettings.vSyncCount,
                Time.fixedDeltaTime, Time.timeScale, QualitySettings.GetQualityLevel(), QualitySettings.antiAliasing,
                QualitySettings.activeColorSpace);
        }

        private int Dispatch(int command)
        {
            if (offlineDesktop)
            {
                if(offlineLife){
                    if(command==7)return skipPanelDraw?1:OfflinePanel(panelId,ids[0],ids[1],eyes[0].width,eyes[0].height,Screen.width,Screen.height,data);
                    bool panelCommand=command==5||command==6;
                    if(panelCommand||command==1||command==2){
                        if(command==6||offlinePanelGeneration==0)offlinePanelGeneration++;
                        if(command==2||offlineWorldGeneration==0)offlineWorldGeneration++;
                        MotionProof.Dispatch(1,data);
                        data[32]=panelCommand?offlinePanelGeneration:offlineWorldGeneration;
                        if(panelCommand && !skipPanelDraw && OfflinePanel(panelId,0,0,0,0,Screen.width,Screen.height,data)!=1)
                            throw new InvalidOperationException("Private panel source copy failed");
                        return 1;
                    }
                    if(command==4||command==8)return 1;
                    if(command==9||command==10)return skipPanelDraw?1:OfflinePanel(-1,0,0,0,0,0,0,data);
                    return MotionProof.Dispatch(command,data);
                }
                if (!motionProof) throw new InvalidOperationException("Unexpected desktop dispatch");
                return MotionProof.Dispatch(command, data);
            }
            ++token;
            if (G3Arm(token, command, Time.frameCount, command==9?panelId:ids[0], ids[1], command==9?Screen.width:eyes[0] ? eyes[0].width : 0,
                command==9?Screen.height:eyes[0] ? eyes[0].height : 0) != 1) throw new InvalidOperationException("G3Arm EVENT_REJECTED command=" + command);
            attached = true;
            GL.IssuePluginEvent(token);
            int result = G3Finish(token, data, data.Length);
            if (result < 1)
            {
                string reason = result == -21 ? "G3Finish MISSED_INLINE_CALLBACK" :
                    result == -20 ? "G3Finish INVALID_OUTPUT_BUFFER" : Marshal.PtrToStringAnsi(G3Failure());
                throw new InvalidOperationException("Render event " + command + " result=" + result + " " + reason);
            }
            if (result == 4)
            {
                ResizeOptics((int)data[0], (int)data[1]);
                return 2;
            }
            return result;
        }

        // Native has retired its publication and texture validation cache.
        // Keep the current source, anchors and scale. Draw on a new pose.
        private void ResizeOptics(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
                throw new InvalidOperationException("Invalid optical dimensions");
            AdvanceComparison(true);
            if (desktop) desktop.source = null;
            if (eye) eye.targetTexture = null;
            for (int i = 0; i < eyes.Length; ++i)
                if (eyes[i] && RenderTexture.active == eyes[i]) RenderTexture.active = null;
            ReleaseTargets(0);
            opticalWidth = width;
            opticalHeight = height;
            AllocateWorld(true);
        }

        private void ReleaseTargets(int first)
        {
            for (int i = first; i < eyes.Length; ++i)
            {
                if (eyes[i]) { eyes[i].Release(); UnityObject.Destroy(eyes[i]); }
                eyes[i] = null;
                ids[i] = 0;
            }
        }

        private void AllocatePair(int first, int width, int height)
        {
            for (int i = first; i < first + 2; ++i)
            {
                RenderTexture t = eyes[i] = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                if (!t.Create() || !t.IsCreated() || t.width != width || t.height != height)
                    throw new InvalidOperationException("Eye allocation failed");
                if(interfaceMode)Realize(t);
                ids[i] = t.GetNativeTextureID();
                if (ids[i] <= 0) throw new InvalidOperationException("Invalid texture name");
                for (int j = 0; j < i; j++)
                    if (ids[i] == ids[j]) throw new InvalidOperationException("Aliased eyes");
            }
        }

        private void SetPhase(Phase next)
        {
            phase = next;
            phaseSince = Time.realtimeSinceStartup;
            bank = !motionControl && !occlusionTest && phase == Phase.Reduced ? 2 : 0;
            if (motionControl)
            {
                Evidence.Write("motion block={0} frame={1}", next, Time.frameCount);
                if (!offlineDesktop && (next == Phase.Reduced || next == Phase.After))
                    Cue(next == Phase.Reduced ? 440 : 770, 1);
            }
            ShowModes();
            if (offlineDesktop) return;
            if (phase == Phase.Before) Cue(660, 1);
            if (phase == Phase.Complete) Cue(880, 2);
            if (phase == Phase.Cancelled) Cue(330, 2);
        }

        private void StartComparison()
        {
            // Optional one-shot test. Keep both sets alive until native retirement.
            RenderTexture saved = RenderTexture.active;
            try
            {
                AllocatePair(2, eyes[0].width * 3 / 4, eyes[0].height * 3 / 4);
            }
            catch (Exception error)
            {
                RenderTexture.active = saved;
                ReleaseTargets(2);
                Evidence.Write("Profile allocation unavailable {0}", error.Message);
                SetPhase(Phase.Cancelled);
                return;
            }
            finally { RenderTexture.active = saved; }
            SetPhase(Phase.Before);
        }

        private void AdvanceComparison(bool cancel)
        {
            if (phase < Phase.Before || phase > Phase.After) return;
            if (cancel) SetPhase(Phase.Cancelled);
            else if (Time.realtimeSinceStartup - phaseSince >= (motionControl ? (offlineDesktop ? 3f : 15f) : 4f))
                SetPhase(phase == Phase.Before ? Phase.Reduced :
                    (phase == Phase.Reduced ? Phase.After : Phase.Complete));
        }

        private void StartSession()
        {
            Evidence.Write(offlineDesktop ? "synthetic stereo frame={0}" : "START G3 same-frame event frame={0}", Time.frameCount);
            Dispatch(0);
            initialized = true;
            opticalWidth=(int)data[0];opticalHeight=(int)data[1];
            GameObject owner = new GameObject("ShelterVR tracked camera");
            owner.tag = "Untagged";
            eye = (Camera)owner.AddComponent(typeof(Camera));
            eye.enabled = false;
            eyeTiming = (EyeTiming)owner.AddComponent(typeof(EyeTiming));
            eyeTiming.probe = eye;
            UnityObject.DontDestroyOnLoad(owner);
            AllocateWorld();
        }
        private void AllocateWorld() { AllocateWorld(false); }
        private void AllocateWorld(bool exact)
        {
            int w=opticalWidth,h=opticalHeight;
            RenderTexture saved = RenderTexture.active;
            try
            {
                for (;;)
                {
                    int width = w * resolution / 100, height = h * resolution / 100;
                    try
                    {
                        AllocatePair(0, width, height);
                        break;
                    }
                    catch (Exception ex)
                    {
                        RenderTexture.active = saved;
                        ReleaseTargets(0);
                        Evidence.Write("allocation failed {0}x{1} {2}", width, height, ex.Message);
                        if (exact || resolution <= 50) throw;
                        resolution = resolution > 75 ? 75 : 50;
                    }
                }
            }
            finally { RenderTexture.active = saved; }
            Evidence.Write("recommended={0}x{1} actual={2}x{3} left={4} right={5} sRGB={6} scale={7}",
                w, h, eyes[0].width, eyes[0].height, ids[0], ids[1], eyes[0].sRGB, resolution);

        }
        private void StartStereo()
        {
            if(!initialized)StartSession();
            if(!eyes[0])AllocateWorld();
            if((nativeVisibility && (forest!=null || interfaceMode)) || (motionProof && MotionProof.CubMotion))
                cubViews=new CubViews(game);
            layerDistances = main.layerCullDistances;
            if (motionControl)
            {
                diagnosticDistances = (float[])layerDistances.Clone();
                foreach (int layer in new int[] { 0, 10, 11, 12 })
                    if (diagnosticDistances[layer] == 0 || diagnosticDistances[layer] > 32)
                        diagnosticDistances[layer] = 32;
            }
            if (forest != null && resolution == 100 && Environment.GetEnvironmentVariable("SHELTERVR_G3_VIEWS") == "1")
            {
                eyeTiming.views = viewProbe = new ViewProbe();
                RecordCamera("private-eye", eye);
            }
            // Preparation once on the loaded forest, before any stereo eye draws.
            // Shader-compatible original renderers and sufficiently large
            // groups with common positive scale, no per-frame preparation.
            if(Application.loadedLevelName == "01_Forest"){
                if(nativeVisibility && !earlyBatch)throw new InvalidOperationException("Missed early visibility registration");
                if(!earlyBatch)ForestBatch.ApplyForest();
            }
            Settings();
            if (Application.loadedLevelName == "01_Forest" && nativeVisibility && (forest != null || interfaceMode) &&
                (!motionProof || Environment.GetEnvironmentVariable("SHELTERVR_TREE_PROOF") != "1")) TreeProof.TryStart();
            if(!interfaceMode)AudioTrace.Start(offlineDesktop);
            else if(!worldHooks){Dispatch(8);AudioTrace.Start(offlineDesktop);worldHooks=true;}
            if(interfaceMode)FireSurface.Begin(main.projectionMatrix);
            if(interfaceMode && nightCover==null) nightCover=NightCover.Begin(main,offlineDesktop);
            if(offlineLife && ChapterProof.Active)ChapterProof.Begin();
            status = "G3   Waiting for a level tracked view";
        }

        private bool EyeOcclusion
        {
            get { return (nativeVisibility && Application.loadedLevelName == "01_Forest") || (interfaceMode && Application.loadedLevelName != "01_Forest" && main && main.useOcclusionCulling) || (occlusionTest && phase == Phase.Reduced) ||
                (motionProof && MotionProof.EarlyOcclusion); }
        }

        private float Draw(int index, Vector3 origin, Quaternion heading, Matrix4x4 projection)
        {
            int n = index * 16;
            Vector3 position = origin + heading * new Vector3(data[n+3], data[n+7], data[n+11]) * UnitsPerMeter;
            Quaternion rotation = heading * Quaternion.LookRotation(new Vector3(data[n+2], data[n+6], data[n+10]),
                new Vector3(data[n+1], data[n+5], data[n+9]));
            projection.m00 = data[n+12];
            projection.m11 = data[n+13];
            projection.m02 = data[n+14];
            projection.m12 = data[n+15];
            RenderTexture target = eyes[bank + index];
            if (!target || !target.IsCreated()) throw new InvalidOperationException("Eye resource lost");
            if (index == 0)
            {
                eye.CopyFrom(main);
                if (motionProof && MotionProof.Empty) eye.cullingMask = 0;
                eye.enabled = false;
                eye.layerCullDistances = motionControl && phase == Phase.Reduced ? diagnosticDistances : layerDistances;
                eye.layerCullSpherical = main.layerCullSpherical;
                eye.depthTextureMode = main.depthTextureMode;
                // CopyFrom restores the stock flag. The private stereo
                // camera enables baked occlusion only in a diagnostic mode.
                eye.useOcclusionCulling = EyeOcclusion;
            }
            eye.targetTexture = target;
            eye.rect = new Rect(0, 0, 1, 1);
            eye.aspect = (float)target.width / target.height;
            eye.transform.position = position;
            eye.transform.rotation = rotation;
            eye.ResetWorldToCameraMatrix();
            eye.projectionMatrix = projection;
            eyeTiming.index = index;
            eyeTiming.verifyDistances = motionControl && eyeTiming.verifiedPhase[index] != (int)phase
                ? (phase == Phase.Reduced ? diagnosticDistances : layerDistances) : null;
            eyeTiming.phase = (int)phase;
            if (viewProbe != null) viewProbe.Record(index, position, rotation, projection);
            RenderView(position, rotation);
            if(offlineLife && ChapterProof.PixelTick!=0){
                if(nightCover!=null)nightCover.Reference(true);
                try { VisibilityProof.Moving(eye,target,run,ChapterProof.PixelTick,index,rotation,nightCover); }
                finally { if(nightCover!=null)nightCover.Reference(false); }
            }
            if(motionProof && MotionProof.SampleTick!=0)
                VisibilityProof.Moving(eye,target,run,MotionProof.SampleTick,index,rotation,null);
            return Timeline.Heading(rotation * Vector3.forward);
        }

        private void Frame()
        {
            if(interfaceMode && FrameInterface())return;
            if (!desktop)
            {
                if (initialized || main) StopStereo("scene unloaded");
                else FindScene();
                return;
            }
            if(motionProof && MotionProof.MirrorTest)
            {
                if(!initialized) VisibilityProof.Pixels("stock",null);
                if(MotionProof.MirrorSample!=0) VisibilityProof.Pixels("final",null);
            }
            desktop.Restore();
            desktop.source = null;
            if (!main || !player || !orbit || !listener || !listener.enabled || !main.enabled ||
                Camera.main != main || orbit.camera != main || playerCamera.GetValue(player) as Behaviour != orbit ||
                main.targetTexture || !GameplayScene())
            {
                StopStereo("scene or ownership changed");
                return;
            }
            Timeline.Sample r = new Timeline.Sample();
            r.eof = Timeline.Now();
            Timeline.Eof();
            r.collections = Timeline.Collections();
            r.modes = (tint && tint.enabled && showTint ? 1 : 0) |
                (desktop.frame == Time.frameCount && desktop.mirrored ? 2 : 0) | (interpolate ? 4 : 0);
            r.update = updateStamp;
            r.frame = Time.frameCount;
            if (desktop.frame == r.frame) { r.desktopStart = desktop.begin; r.desktopEnd = desktop.end; }
            r.fixedCount = fixedCount;
            r.fixedTime = Time.fixedTime;
            r.game = Time.time;
            r.delta = Time.deltaTime;
            r.smooth = Time.smoothDeltaTime;
            r.camera = main.transform.position;
            r.player = player.transform.position;
            r.playerYaw = Timeline.Heading(player.transform.forward);
            r.orbit = (Vector2)angle.GetValue(orbit);
            r.mouse = Input.GetAxis("Mouse X");
            r.stick = motionProof ? MotionProof.Turn : Input.GetAxisRaw("X Axis 2");
            Vector3 forward = main.transform.forward;
            r.yaw = Timeline.Heading(forward);
            r.pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            try
            {
                if (audit != null) { audit.Observe("next-ordinary", false); audit = null; }
                if (!interfaceMode && Paused())
                {
                    AdvanceComparison(true);
                    if (initialized && !suspended) Dispatch(4);
                    recenter = false;
                    suspended = true;
                    r.status = 3;
                    return;
                }
                suspended = false;
                if (!initialized)
                {
                    StartStereo();
                    return;
                }
                if (motionControl && phase == Phase.Idle && Mathf.Abs(r.stick) > .15f)
                    SetPhase(Phase.Before);
                AdvanceComparison(recenter);
                r.profile = (int)phase;
                r.percent = bank == 0 ? resolution : 75;
                r.status = Dispatch(recenter ? 2 : 1);
                r.pose = Timeline.Now();
                Timeline.Pose();
                if (r.status == 2)
                {
                    AdvanceComparison(true);
                    if(interfaceMode)GamepadMenu.Runtime(false);
                    return;
                }
                r.generation = (int)data[32];
                bool checking = generation != r.generation;
                if (checking)
                {
                    generation = r.generation;
                    recenter = false;
                    audit = new VisibilityAudit(game);
                }
                anchor.Sample(ref r, Time.fixedDeltaTime, interpolate);
                if(motionProof)MotionProof.CaveView(ref r);
                if(offlineLife && ChapterProof.Active)ChapterProof.View(ref r,interfaceControls);
                if(cubTrace!=null)cubTrace.Before(ref r);
                Quaternion heading = Quaternion.AngleAxis(r.heading, Vector3.up);
                if(offlineLife && ChapterProof.Active && ChapterProof.riverPitch!=0)
                    heading=heading*Quaternion.AngleAxis(ChapterProof.riverPitch,new Vector3(1,0,0));
                if(nightCover!=null){
                    Vector3 lampAnchor=r.player;
                    if(offlineLife && ChapterProof.Active && Application.loadedLevelName=="04_Night")heading=ChapterProof.NightView(ref r,ref lampAnchor);
                    try { nightCover.Pair(r.origin,heading,data,r.frame,lampAnchor); }
                    catch(Exception ex){
                        ReleaseNightCover();
                        Evidence.Write("Night cover disabled {0}",ex.Message);
                    }
                }
                Quaternion stockRotation = main.transform.rotation;
                Matrix4x4 projection = main.projectionMatrix;
                if(offlineLife && ChapterProof.PixelTick>10000 && FireSurface.Surface)
                    FlameProof.Test(run,ChapterProof.PixelTick);
                RenderTexture saved = RenderTexture.active;
                bool hideTint = !showTint && tint && tint.enabled;
                // Align the visual child with the camera's completed-tick bracket.
                // Keep the simulation root, collision sibling and animation intact.
                bool align = r.visualPlayer != r.player && playerGraphics && playerGraphics.parent == player.transform;
                Vector3 local = new Vector3();
                if (align) local = playerGraphics.localPosition;
                else r.visualPlayer = r.player;
                try
                {
                    if (align) playerGraphics.position += r.visualPlayer - r.player;
                    if (hideTint) tint.enabled = false;
                    if(cubViews!=null)cubViews.Apply(ref r);
                    if(cubTrace!=null)cubTrace.Check(0);
                    eyeTiming.flags = 0;
                    r.lYaw = Draw(0, r.origin, heading, projection);
                    r.left = Timeline.Now();
                    Timeline.Drawn(0);
                    if(cubTrace!=null)cubTrace.Check(1);
                    CheckState(ref r, stockRotation);
                    if (checking) audit.Observe("left", true);
                    r.rYaw = Draw(1, r.origin, heading, projection);
                    r.right = Timeline.Now();
                    if(offlineLife && ChapterProof.Active)ChapterProof.After();
                    Timeline.Drawn(1);
                    if(cubTrace!=null)cubTrace.Check(2);
                    CheckState(ref r, stockRotation);
                    if (checking) audit.Observe("right", true);
                    if (motionControl && (eyeTiming.verifiedPhase[0] != r.profile || eyeTiming.verifiedPhase[1] != r.profile))
                        throw new InvalidOperationException("Unverified diagnostic range");
                    r.occlusion = (occlusionTest ? 1 : 0) | (main.useOcclusionCulling ? 2 : 0) | eyeTiming.flags;
                    bool expected = EyeOcclusion;
                    if (eyeTiming.flags != (expected ? 12 : 48))
                        throw new InvalidOperationException("Unexpected eye occlusion state");
                    if (bank != 0)
                    {
                        // Keep both compositor images unchanged in name and size.
                        // Only the scene rasterization uses smaller targets.
                        eye.targetTexture = null;
                        r.blitStart = Timeline.Now();
                        for (int i = 0; i < 2; ++i)
                        {
                            if (!eyes[i] || !eyes[i].IsCreated()) throw new InvalidOperationException("Submission target lost");
                            Graphics.Blit(eyes[bank+i], eyes[i]);
                        }
                        r.blitEnd = Timeline.Now();
                    }
                }
                finally
                {
                    if(cubViews!=null)cubViews.Restore();
                    if (align && playerGraphics) playerGraphics.localPosition = local;
                    if(cubTrace!=null)cubTrace.Check(3);
                    if(nightCover!=null && nightCover.rangeTrial)nightCover.Attenuate(false);
                    eye.targetTexture = null;
                    RenderTexture.active = saved;
                    if (hideTint && tint) tint.enabled = true;
                    if (EyeOcclusion) eye.useOcclusionCulling = false;
                }
                if(motionProof && MotionProof.MirrorSample!=0)
                {
                    VisibilityProof.Pixels("left", eyes[0]);
                    VisibilityProof.Pixels("right", eyes[1]);
                }
                if(interfaceMode)DrawTutorials();
                if(offlineLife && ChapterProof.Nurture)
                    ChapterProof.Day(eyes,data);
                r.status = Dispatch(3);
                if (r.status == 2)
                {
                    AdvanceComparison(true);
                    if(interfaceMode)GamepadMenu.Runtime(false);
                    return;
                }
                if(interfaceMode){GamepadMenu.Runtime(!departing);LoadingPresented("world");}
                if (viewProbe != null && r.status == 1 && pairs > 30 && phase == Phase.Idle && !showTint &&
                    resolution == 100 && viewProbe.Select(r.frame, Timeline.EyeCycles, r.lYaw))
                {
                    Cue(880, 2);
                    Evidence.Write("dense view cue after frame={0}", r.frame);
                }
                if (!desktop.failed && projection.m00 > 0 && projection.m11 > 0)
                {
                    // Crop the prior left eye to the desktop FOV. Keep the original
                    // GUI pass, input and listener on the main camera.
                    float w = Mathf.Clamp(data[12] / projection.m00, 0f, 1f);
                    float h = Mathf.Clamp(data[13] / projection.m11, 0f, 1f);
                    desktop.crop = new Rect(Mathf.Clamp((1f - data[14] - w) * .5f, 0f, 1f - w),
                        Mathf.Clamp((1f - data[15] - h) * .5f, 0f, 1f - h), w, h);
                    desktop.source = eyes[0];
                    if(motionProof && MotionProof.MirrorSample!=0)
                        Evidence.Write("mirror proof tick={0} crop={1:R},{2:R},{3:R},{4:R}",MotionProof.MirrorSample,
                            desktop.crop.x,desktop.crop.y,desktop.crop.width,desktop.crop.height);
                }
                if (r.status == 1 && (++pairs == 1 || interfaceMode && worldFirst))
                {
                    worldFirst=false;
                    if(interfaceMode && Application.loadedLevelName=="05_Forest" &&
                       Environment.GetEnvironmentVariable("SHELTERVR_ROLL_PREVIEW")=="1" &&
                       !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHELTERVR_G4_SAVE")))
                        StartCoroutine(GamepadMenu.CreditsPreview());
                    if (nativeVisibility || (motionProof && MotionProof.EarlyOcclusion && !MotionProof.OriginalWind))
                        LoopTrace.WindOwner(main);
                    if (launchFocus != null) launchFocus.Record("first pair", false);
                    Evidence.Write("G3 first stereo pair accepted frame={0} fixed={1}", r.frame, fixedCount);
                    ShowModes();
                }
            }
            catch { r.status = -1; throw; }
            finally {
                if(interfaceMode){
                    InterfaceGui.Record(ref r);if(!interfaceControls)r.uiFlags|=8;
                    if(introProof && introQueued && r.status==1){
                        if((r.uiFlags&4)!=0)creditFrames++;
                        if((r.uiFlags&2)!=0)promptFrames++;
                    }
                }
                r.done = Timeline.Now(); Timeline.Add(r);
            }
        }

        private void CheckState(ref Timeline.Sample r, Quaternion rotation)
        {
            if (r.frame != Time.frameCount || r.fixedCount != fixedCount || r.fixedTime != Time.fixedTime ||
                r.game != Time.time || main.transform.position != r.camera || main.transform.rotation != rotation ||
                player.transform.position != r.player || Camera.main != main || !listener.enabled || eye.enabled)
                throw new InvalidOperationException("State changed during stereo render");
        }

        private void RecordCaptureShutdown() { StopStereo("observer shutdown"); }
        private void StopStereo(string reason)
        {
            StopStereo(reason, false);
        }
        private void StopStereo(string reason, bool manual)
        {
            if (stopped) return;
            stopped = true;
            if(interfaceMode){
                interfaceObserver=null;
                try{PrivateSettings.Save();}catch(Exception error){Evidence.Write("private settings save error {0}",error.Message);}
                ReleaseNightCover();
                FireSurface.End();InterfaceGui.Finish();GamepadMenu.Stop();
                if(cursorMaterial)UnityObject.Destroy(cursorMaterial);
                if(unityPanelMaterial)UnityObject.Destroy(unityPanelMaterial);
                if(offlineLife)OfflinePanel(0,0,0,0,0,0,0,data);
            }
            try { TreeProof.Restore(); }
            catch(Exception e) { Evidence.Write("forest physics cleanup failure {0}",e.Message); }
            if(cubViews!=null){ cubViews.Finish(); cubViews=null; }
            LoopTrace.WindOwner(null);
            status = "G3   Desktop only. " + reason;
            Evidence.Write("G3 stop frame={0} pairs={1} reason={2}", Time.frameCount, pairs, reason);
            try
            {
                if (desktop) { desktop.Restore(); desktop.source = null; }
                try { AudioTrace.Stop(run); }
                catch(Exception error) { Evidence.Write("audio trace retirement error {0}",error.Message); }
                int retired = attached ? G3Stop() : 1;
                if (attached) Evidence.Write("G3 native retirement={0}", retired);
                else Evidence.Write("G3 native retirement skipped (no event issued)");
                if (retired != 0)
                {
                    int count = 0;
                    foreach (RenderTexture t in eyes) if (t) count++;
                    int width = eyes[0] ? eyes[0].width : 0, height = eyes[0] ? eyes[0].height : 0;
                    ReleaseTargets(0);
                    if(panelTarget){panelTarget.Release();UnityObject.Destroy(panelTarget);panelTarget=null;}
                    Evidence.Write("G3 managed targets released={0}", count);
                    if (manual && retired == 1 && viewProbe != null && initialized && !suspended && !unfocused &&
                        phase == Phase.Idle && resolution == 100 && !showTint &&
                        main && eye && player && width > 0 && Application.loadedLevelName == "01_Forest")
                    {
                        eyeTiming.views = null;
                        try
                        {
                            RecordCamera("private-eye-exit", eye);
                            viewProbe.Run(eye, eyeTiming, tint, width, height, run, game);
                        }
                        catch (Exception error) { Evidence.Write("view comparison failed {0}", error); }
                    }
                }
                if (eye) UnityObject.Destroy(eye.gameObject);
                if(interfaceMode)Evidence.Write("G4 retirement panels={0} worlds={1}",panelPairs,worldEntries);
                if (desktop) UnityObject.Destroy(desktop);
                Timeline.Save(run);
            }
            catch (Exception ex) { Evidence.Write("G3 cleanup failure {0}", ex); }
        }
    }
}
