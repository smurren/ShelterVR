using System;
using System.Reflection;
using UnityEngine;

namespace ShelterVR.G1B
{
    // Axis calls are redirected only in the disposable offline game assembly.
    // The game's own movement, collision, camera and animation code consumes them.
    public static class MotionProof
    {
        private static int firstTick, turnReads, walkReads;
        private static bool running, ideal, moving, walking, slow, sprint;
        private static bool residualAudio;
        private static bool ridge, dense, survey, arc;
        private static float lift;
        internal static bool CubMotion { get; private set; }
        internal static bool MirrorTest { get; private set; }
        internal static bool CheckWind { get; private set; }
        internal static bool OriginalWind { get; private set; }
        internal static int MirrorSample { get; private set; }
        private static int audioStep, audioCalls;
        private static AudioClip[] audioClips;
        private static AudioSource ambient;
        private static object audioManager;
        private static MethodInfo playSound;
        private static int audioLimit;
        private static string[] ProofClips()
        {
            // Include untreated streams and known resident controls. Limit these
            // lists and lookups to the two explicit silent desktop exercises.
            if(survey) return new string[] {
                "mommy_run_release4_DIA", "cub_worried_distance02_DIA", "cub_worried_distance05_DIA",
                "mommy_butting4_FLY", "cub_worried_distance01_DIA", "cub_worried_distance07_DIA",
                "cub_worried_distance04_DIA", "cub_whimper_3_DIA", "mommy_run_release1_DIA",
                "cub_worried_distance_DIA", "cub_whimper_1_DIA", "cub_whimper_6_DIA",
                "cub_worried_distance06_DIA", "cub_whimper_7_DIA", "mommy_run_release5_DIA",
                "mommy_butting2_FLY", "mommy_run_release2_DIA", "cub_whimper_5_DIA",
                "cub_whimper_2_DIA", "cub_worried_distance08_DIA", "cub_worried_distance03_DIA",
                "cub_whimper_4_DIA", "mommy_butting1_FLY", "mommy_run_release3_DIA",
                "mommy_butting3_FLY", "cub_exited_yelp_3_DIA", "mommy_mousecall1_DIA",
                "cub_turn1_FLY", "frog_jump_FX", "cub_small_happy_yelp_3_DIA" };
            return new string[] {
                "rustle_loop_FLY", "cub_small_happy_yelp_2_DIA", "cub_small_happy_yelp_8_DIA", "cub_small_happy_yelp_6_DIA",
                "cub_small_happy_yelp_1_DIA", "cub_small_happy_yelp_3_DIA", "cub_small_happy_yelp_4_DIA",
                "cub_small_happy_yelp_5_DIA", "cub_small_happy_yelp_7_DIA", "cub_small_happy_yelp_9_DIA",
                "svalaMONO_AFX" };
        }
        internal static bool IsWalkRoute(string mode)
        { return mode=="WalkFull" || mode=="WalkEmpty" || mode=="WalkSlow" || mode=="WalkRun"; }
        internal static bool UsesEarlyBatch(string mode)
        { return IsWalkRoute(mode) || mode=="AudioResidual" || mode=="AudioSurvey" || (mode!=null && mode.StartsWith("Ridge")); }
        private static int stepIndex, sampled;
        internal static int SampleTick { get; private set; }
        internal static bool Empty { get; private set; }
        internal static bool EarlyOcclusion { get; private set; }
        internal static float Turn { get; private set; }
        internal static float Walk { get; private set; }

        internal static void Begin(string mode, int tick, Assembly game)
        {
            if (Environment.GetEnvironmentVariable("SHELTERVR_OFFLINE") != "1")
                throw new InvalidOperationException("Motion proof requires isolated desktop");
            if (Environment.GetEnvironmentVariable("SHELTERVR_TREE_PROOF") == "1") TreeProof.Begin();
            Encounter.Begin(game,tick);
            walking=IsWalkRoute(mode);
            ridge=mode.StartsWith("Ridge");
            MirrorTest=mode=="RidgeMirror";
            CheckWind=mode=="RidgeAudit";
            OriginalWind=mode=="RidgeOriginal";
            dense=mode=="RidgeDense";
            CubMotion=(mode=="RidgeArc" || dense || mode=="WalkRun") && Environment.GetEnvironmentVariable("SHELTERVR_STOCK_CUBS")!="1";
            arc=mode=="RidgeArc";
            survey=mode=="AudioSurvey";
            residualAudio=survey || mode=="AudioResidual";
            slow=mode=="WalkSlow";
            sprint=mode=="WalkRun";
            Empty = mode == "Empty" || mode == "IdealEmpty" || mode=="WalkEmpty" || residualAudio || mode=="RidgeEmpty";
            EarlyOcclusion=mode=="IdealEarlyOn" || UsesEarlyBatch(mode);
            ideal=mode=="IdealFull" || mode=="IdealEmpty" || mode=="IdealEarlyOn" || mode=="IdealEarlyOff" || ridge && mode!="RidgeReal";
            moving=EarlyOcclusion && Environment.GetEnvironmentVariable("SHELTERVR_MOVING_PIXELS")=="1";
            if (ideal) Time.captureFramerate = 120;
            firstTick = tick;
            running = true;
            if(residualAudio) PrepareAudio(game);
            Evidence.Write("motion start mode={0} tick={1} capture={2}", mode, tick, Time.captureFramerate);
        }

        private static void PrepareAudio(Assembly game)
        {
            if(Environment.GetEnvironmentVariable("SHELTERVR_SILENT_MIXER")!="1" ||
               Environment.GetEnvironmentVariable("SHELTERVR_AUDIO_TRACE")!="1")
                throw new InvalidOperationException("Residual audio proof requires isolated software mixing and tracing");
            string[] residualClips=ProofClips();
            audioLimit=survey?6*residualClips.Length:12*(residualClips.Length+1);
            audioClips=new AudioClip[residualClips.Length];
            foreach(UnityEngine.Object item in Resources.FindObjectsOfTypeAll(typeof(AudioClip)))
            {
                int index=Array.IndexOf(residualClips,item.name);
                if(index<0)continue;
                if(audioClips[index])throw new InvalidOperationException("Ambiguous audio proof clip "+item.name);
                audioClips[index]=(AudioClip)item;
            }
            foreach(AudioClip clip in audioClips)
                if(!clip)throw new InvalidOperationException("Missing residual audio proof clip");
            Type manager=game.GetType("AudioManager",true);
            audioManager=manager.GetProperty("Get").GetValue(null,null);
            playSound=manager.GetMethod("PlaySound",new Type[]{typeof(AudioClip),typeof(Vector3)});
            if(audioManager==null || playSound==null)throw new InvalidOperationException("Stock audio manager unavailable");
            audioStep=50;
            if(survey)return;
            ambient=(AudioSource)new GameObject("Isolated audio proof").AddComponent(typeof(AudioSource));
            ambient.enabled=false;
            ambient.playOnAwake=false;
            ambient.loop=true;
            ambient.clip=audioClips[audioClips.Length-1];
            ambient.transform.position=Camera.main.transform.position;
        }

        private static void ExerciseAudio()
        {
            if(!AudioTrace.Enabled)throw new InvalidOperationException("Residual audio trace inactive");
            if(survey)
            {
                // Coprime stride visits all 30 clips, rotating order per round.
                int n=audioClips.Length;
                int index=(audioCalls*17+audioCalls/n*7)%n;
                playSound.Invoke(audioManager,new object[]{audioClips[index],Camera.main.transform.position});
                ++audioCalls;
                audioStep+=8;
                return;
            }
            // Each batch exercises actual stock source creation and Play, then
            // the same disable/enable/Play boundary as a spatial scene source.
            int operation=audioCalls%(audioClips.Length+1);
            if(operation<audioClips.Length-1)
                playSound.Invoke(audioManager,new object[]{audioClips[operation],Camera.main.transform.position});
            else if(operation==audioClips.Length-1)
            {
                AudioTrace.EnableSource(ambient,true,false);
                AudioTrace.PlaySource(ambient,23);
            }
            else AudioTrace.EnableSource(ambient,false,true);
            ++audioCalls;
            audioStep+=11;
        }

        internal static void Step(int tick)
        {
            int step = tick-firstTick-1;
            if(arc)
            {
                stepIndex=step+1;
                // Two complete sweeps at each of two gameplay positions.
                // Drive the stock camera through both limits using ordinary axes.
                int k=step<930 ? step : step-930;
                lift=k<64 ? -1f : k>=315 && k<395 ? 1f : 0;
                Turn=k>=65 && k<315 ? .5f : k>=395 && k<645 ? -.5f :
                    k>=645 && k<666 ? .4f : 0;
                Walk=step>=690 && step<920 ? -1 : 0;
                return;
            }
            if(ridge)
            {
                stepIndex=step+1;
                // Repeat the same 30-degree sector at normal and maximum height.
                int part=step%300;
                lift=step>=280 && step<350 ? 1f : 0f;
                Walk=step>=650 && step<750 ? -1 : step>=780 && step<880 ? 1 : 0;
                // First 30 ticks rotate into the negative-heading valley sector.
                Turn=dense && step<30 ? 1f : part<50 ? 0 : part<100 ? .2f : part<150 ? -.2f :
                    part<200 ? .2f : part<250 ? -.2f : 0;
                return;
            }
            if(residualAudio) { stepIndex=step; Turn=Walk=0; return; }
            if(walking)
            {
                // Four repeated out-and-back routes with stationary boundaries.
                stepIndex=step+1;
                int part=step%600;
                Turn=0;
                Walk=part>=50 && part<275 ? -1 : part>=325 && part<550 ? 1 : 0;
                return;
            }
            step=step%900;
            stepIndex=step+1;
            Turn = step < 50 ? 0 : step < 200 ? .65f : step < 350 ? -.65f :
                step < 600 ? 0 : step < 700 ? .6f : step < 800 ? -.6f : step < 850 ? .15f : 0;
            Walk = step >= 375 && step < 475 ? -1 : step >= 485 && step < 585 ? 1 :
                step >= 600 && step < 800 ? -1 : 0;
        }

        private static readonly string[] devices = new string[] { "Isolated simulated gamepad" };
        public static string[] Devices() { return devices; }

        public static float Axis(string name)
        {
            if (!running) return 0;
            if(Encounter.Active)return Encounter.Axis(name);
            if (name == "X Axis 2") { turnReads++; return Turn; }
            if (name == "Y Axis 2") return lift;
            if (name == "Y Axis") { walkReads++; return Walk; }
            // Positive Move Axis is the stock sneak mode. Axis magnitude
            // alone did not materially change measured walking speed.
            if (name == "Move Axis" && slow && Walk!=0) return 1;
            if (name == "Move Axis" && sprint && stepIndex>1200 && Walk!=0) return -1;
            return 0;
        }

        internal static bool Complete(int tick, int pairs)
        {
            int required=arc?2220:residualAudio?1740:walking?2400:MirrorTest?450:900;
            if (tick - firstTick < required && pairs < 18000) return false;
            running = false;
            if (Environment.GetEnvironmentVariable("SHELTERVR_TREE_PROOF") == "1") TreeProof.Finish();
            if(residualAudio)
            {
                if(!survey) UnityEngine.Object.Destroy(ambient.gameObject);
                if(audioCalls!=audioLimit)throw new InvalidOperationException("Incomplete residual audio playback coverage");
                foreach(AudioClip clip in audioClips) Evidence.Write("proof clip={0}",clip.name);
                Evidence.Write("residual audio proof operations={0}",audioCalls);
            }
            moving=EarlyOcclusion && Environment.GetEnvironmentVariable("SHELTERVR_MOVING_PIXELS")=="1";
            if (ideal) Time.captureFramerate = 0;
            Evidence.Write("motion finish ticks={0} turnReads={1} walkReads={2} pairs={3}",
                tick - firstTick, turnReads, walkReads, pairs);
            if (tick-firstTick < required || turnReads < required-100 || walkReads < required-100)
                throw new InvalidOperationException("Insufficient stock input consumption");
            return true;
        }

        // Isolate eye rendering at two measured tunnel anchors. The simulation
        // continues outside. These synthetic poses do not test cave triggers.
        internal static void CaveView(ref Timeline.Sample r)
        {
            if(!arc || stepIndex<1680)return;
            int i=stepIndex-1680;
            r.origin=i<270?new Vector3(53.6f,26.43f,244.58f):new Vector3(28.29f,27.16f,242.4f);
            r.heading=-180f+(i%270)*1.4f;
        }

        internal static int Dispatch(int command, float[] data)
        {
            if (command == 0) { data[0] = 4164; data[1] = 4244; }
            else if (command == 1)
            {
                if(residualAudio && audioCalls<audioLimit && stepIndex>=audioStep)ExerciseAudio();
                SampleTick=0;
                MirrorSample=0;
                if(MirrorTest && (stepIndex==85 || stepIndex==385) && sampled!=stepIndex)
                    MirrorSample=sampled=stepIndex;
                if(moving && stepIndex%(arc ? 120 : 60)==30 && sampled!=stepIndex)SampleTick=sampled=stepIndex;
                // Startup shares this array and returns height in data[1].
                // Clear every pose term before constructing either eye basis.
                Array.Clear(data, 0, 32);
                for (int eye = 0; eye < 2; eye++)
                {
                    int i = eye * 16;
                    data[i] = data[i+5] = data[i+10] = 1;
                    float offset=ridge?.033f:.0335f;
                    data[i+3] = eye == 0 ? -offset : offset;
                    if(moving)
                    {
                        // Independent lean and yaw over stock walking and turning.
                        double angle=.51*Math.Sin(stepIndex*.053);
                        float x=data[i+3], c=(float)Math.Cos(angle), s=(float)Math.Sin(angle);
                        data[i]=data[i+10]=c;
                        data[i+2]=s;
                        data[i+8]=-s;
                        data[i+3]=x*c+.23f*(float)Math.Sin(stepIndex*.029);
                        data[i+7]=.09f*(float)Math.Cos(stepIndex*.02);
                        data[i+11]=-x*s+.17f*(float)Math.Sin(stepIndex*.039);
                    }
                    data[i+12] = .71711284f;
                    data[i+13] = .7524562f;
                    data[i+14] = eye == 0 ? -.32075748f : .32075748f;
                }
                data[32] = 1;
            }
            else if (command != 3) throw new InvalidOperationException("Unexpected motion event");
            return 1;
        }
    }
}
