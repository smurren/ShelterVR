using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    public static class Bootstrap
    {
        private static bool attempted;
        private static bool duplicateReported;

        public static void Initialize(Component host)
        {
            if (attempted)
            {
                if (!duplicateReported)
                {
                    duplicateReported = true;
                    Evidence.Write("duplicate-initialization ignored");
                }
                return;
            }

            attempted = true;
#if G1C
            GameObject owner = null;
#endif
            try
            {
                Evidence.Open(Application.dataPath);
#if G1C
                owner = new GameObject("ShelterVR G1C Observer");
                owner.tag = "Untagged";
                UnityObject.DontDestroyOnLoad(owner);
                var observer = (Observer)owner.AddComponent(typeof(Observer));
#else
                var observer = (Observer)host.gameObject.AddComponent(typeof(Observer));
#endif
                observer.Configure(host.GetType().Assembly);
                Evidence.Write("initialized unity={0} dataPath={1} host={2} duplicateGuard=enabled",
                    Application.unityVersion, Application.dataPath, host.GetInstanceID());
#if G1C
                Evidence.Write("observer-owner id={0} loader={1} persistent=True", owner.GetInstanceID(),
                    host.gameObject.GetInstanceID());
#endif
                WindowedDisplay.RecordRequest();
            }
            catch (Exception error)
            {
                Evidence.Write("initialization-failed {0}: {1}", error.GetType().Name, error.Message);
#if G1C
                if (owner)
                    UnityObject.Destroy(owner);
#endif
            }
        }
    }

    public sealed partial class Observer : MonoBehaviour
    {
        private const int MaxSnapshots = 16;
        private Type playerType;
        private Type effectsType;
        private FieldInfo playerCamera;
        private FieldInfo effectsCamera;
        private bool ready;
        private bool graphicsRecorded;
        private bool quitting;
        private float nextSample;
        private int snapshots;
        private int pendingLevel = -2;
        private int recordedLevel = -2;
        private int pendingMain;
        private int recordedMain;

        internal void Configure(Assembly game)
        {
            playerType = game.GetType("PlayerPhysics", true);
            effectsType = game.GetType("ScreenEffects", true);
            playerCamera = playerType.GetField("_camera", BindingFlags.Instance | BindingFlags.NonPublic);
            effectsCamera = effectsType.GetField("_camera", BindingFlags.Instance | BindingFlags.NonPublic);
#if G1C
            ConfigureCapture(game);
#endif
            ready = true;
        }

        private void Update()
        {
            WindowedDisplay.Observe();
#if G1C
            TickCapture();
#endif
            if (!ready || snapshots >= MaxSnapshots || Time.realtimeSinceStartup < nextSample)
                return;

            nextSample = Time.realtimeSinceStartup + 0.5f;
            try
            {
                if (!graphicsRecorded)
                {
                    graphicsRecorded = true;
                    RecordGraphics();
                }

                int level = Application.loadedLevel;
                Camera main = Camera.main;
                int mainId = Identity(main);
                // Let scene startup settle before enumerating components and cached game references.
                if (level != pendingLevel || mainId != pendingMain)
                {
                    pendingLevel = level;
                    pendingMain = mainId;
                    return;
                }

                if (level != recordedLevel || mainId != recordedMain)
                {
                    snapshots++;
                    recordedLevel = level;
                    recordedMain = mainId;
                    RecordScene(level, mainId);
                }
            }
            catch (Exception error)
            {
                ready = false;
                Evidence.Write("observation-stopped {0}: {1}", error.GetType().Name, error.Message);
            }
        }

        private static void RecordGraphics()
        {
            string version = SystemInfo.graphicsDeviceVersion ?? "";
            string api = "unidentified";
            if (version.IndexOf("OpenGL", StringComparison.OrdinalIgnoreCase) >= 0)
                api = "OpenGL";
            else if (version.IndexOf("Direct3D", StringComparison.OrdinalIgnoreCase) >= 0)
                api = "Direct3D";

            Evidence.Write("graphics api={0} version={1}", api, version);
            Evidence.Write("device name={0} vendor={1} deviceId={2:X4} vendorId={3:X4} memoryMB={4}",
                SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceVendor, SystemInfo.graphicsDeviceID,
                SystemInfo.graphicsDeviceVendorID, SystemInfo.graphicsMemorySize);
            Evidence.Write("capabilities shaderLevel={0} vertexPrograms={1} renderTextures={2} imageEffects={3} shadows={4}",
                SystemInfo.graphicsShaderLevel, SystemInfo.supportsVertexPrograms, SystemInfo.supportsRenderTextures,
                SystemInfo.supportsImageEffects, SystemInfo.supportsShadows);
        }

        private void RecordScene(int level, int mainId)
        {
            Camera[] cameras = Camera.allCameras;
            Evidence.Write("scene index={0} name={1} main={2} activeCameras={3}",
                level, Application.loadedLevelName, mainId, cameras.Length);
            Evidence.Write("screen width={0} height={1} fullscreen={2} quality={3}",
                Screen.width, Screen.height, Screen.fullScreen, QualitySettings.GetQualityLevel());
            for (int i = 0; i < cameras.Length && i < 8; i++)
                RecordCamera("active", cameras[i]);

            UnityObject[] players = UnityObject.FindObjectsOfType(playerType);
            for (int i = 0; i < players.Length && i < 4; i++)
            {
                var cached = playerCamera == null ? null : playerCamera.GetValue(players[i]) as Component;
                Evidence.Write("player-camera player={0} script={1} camera={2} fieldPresent={3}",
                    Identity(players[i]), Identity(cached), Identity(cached ? cached.camera : null),
                    playerCamera != null);
            }

            UnityObject[] effects = UnityObject.FindObjectsOfType(effectsType);
            for (int i = 0; i < effects.Length && i < 4; i++)
            {
                var effect = (Behaviour)effects[i];
                var helper = effectsCamera == null ? null : effectsCamera.GetValue(effect) as GameObject;
                Evidence.Write("screen-effects id={0} enabled={1} ownerCamera={2} helperCamera={3} fieldPresent={4}",
                    Identity(effect), effect.enabled, Identity(effect.camera),
                    Identity(helper ? helper.camera : null), effectsCamera != null);
                if (helper && helper.camera)
                    RecordCamera("screen-effects-helper", helper.camera);
            }

            UnityObject[] listeners = UnityObject.FindObjectsOfType(typeof(AudioListener));
            Evidence.Write("ownership players={0} screenEffects={1} listeners={2}", players.Length, effects.Length,
                listeners.Length);
            for (int i = 0; i < listeners.Length && i < 8; i++)
            {
                var listener = (AudioListener)listeners[i];
                Evidence.Write("listener id={0} object={1} camera={2} enabled={3}",
                    Identity(listener), listener.gameObject.name, Identity(listener.camera), listener.enabled);
            }
        }

        private static void RecordCamera(string role, Camera camera)
        {
            if (!camera)
                return;

            RenderTexture target = camera.targetTexture;
            Evidence.Write("camera role={0} id={1} name={2} tag={3} enabled={4} depth={5} path={6} actualPath={7} target={8}",
                role, Identity(camera), camera.name, camera.tag, camera.enabled, camera.depth, camera.renderingPath,
                camera.actualRenderingPath, Identity(target));
            if (target)
                Evidence.Write("camera-target id={0} name={1} width={2} height={3} depth={4} format={5}",
                    Identity(target), target.name, target.width, target.height, target.depth, target.format);

            Component[] scripts = camera.GetComponents(typeof(MonoBehaviour));
            for (int i = 0; i < scripts.Length && i < 12; i++)
            {
                var script = scripts[i] as Behaviour;
                if (script)
                    Evidence.Write("camera-script camera={0} type={1} enabled={2}",
                        Identity(camera), script.GetType().FullName, script.enabled);
            }
        }

        private static int Identity(UnityObject value)
        {
            return value ? value.GetInstanceID() : 0;
        }

        private void OnApplicationQuit()
        {
            quitting = true;
#if G1C
            RecordCaptureShutdown();
#endif
            Evidence.Finish("shutdown normal OnApplicationQuit");
        }

        private void OnDestroy()
        {
            if (!quitting)
            {
#if G3
                RecordCaptureShutdown();
#elif G2A
                StopGpu();
#endif
                Evidence.Finish("observer-destroyed before OnApplicationQuit");
            }
        }
    }

    internal static class Evidence
    {
#if G3
        private const int MaxLines = 768; // repeated title and chapter generations
#else
        private const int MaxLines = 384;
#endif
        private const int MaxLineLength = 512;
        private static string path;
        private static int lines;
#if G1C
        private static string capturePath;
        private static int captureLines;

        internal static void BeginCapture(string directory)
        {
            string destination = Path.Combine(directory, "capture.log");
            File.WriteAllText(destination, "");
            capturePath = destination;
            captureLines = 0;
        }

        internal static void EndCapture()
        {
            capturePath = null;
        }

        // Each explicitly requested attempt gets its own bounded detail log. Keep the
        // request/result index in the session log even after its detail allowance is used.
        internal static void WriteSession(string format, params object[] args)
        {
            if (path != null)
                Append(format, args);
        }
#endif

        internal static void Open(string dataPath)
        {
#if G3
            string destination = Path.Combine(dataPath, "sheltervr-g3.log");
#elif G2A
            string destination = Path.Combine(dataPath, "sheltervr-g2a.log");
#elif G1C
            string destination = Path.Combine(dataPath, "sheltervr-g1c.log");
#else
            string destination = Path.Combine(dataPath, "sheltervr-g1b.log");
#endif
            File.WriteAllText(destination, "");
            path = destination;
        }

#if G2A
        private static System.Text.StringBuilder deferred;
        internal static void Defer() { deferred = new System.Text.StringBuilder(); }
        internal static void FlushDeferred()
        {
            var buffer = deferred;
            deferred = null;
            if (buffer == null || capturePath == null) return;
            try { File.AppendAllText(capturePath, buffer.ToString()); }
            catch (Exception error) { WriteSession("capture-log-failed {0}", error.Message); }
        }
#endif
        internal static void Write(string format, params object[] args)
        {
#if G1C
            if (capturePath != null)
            {
                if (captureLines < MaxLines)
                {
                    try
                    {
                        string line = FormatLine(format, args) + Environment.NewLine;
#if G2A
                        if (deferred != null) deferred.Append(line);
                        else
#endif
                            File.AppendAllText(capturePath, line);
                        captureLines++;
                    }
                    catch (Exception error)
                    {
                        capturePath = null;
                        WriteSession("capture-log-failed {0}: {1}", error.GetType().Name, error.Message);
                    }
                }
                return;
            }
#endif
            if (path != null && lines < MaxLines)
                Append(format, args);
        }

        internal static void Finish(string message)
        {
            if (path != null)
                Append(message, new object[0]);
            path = null;
        }

        private static void Append(string format, object[] args)
        {
            try
            {
                File.AppendAllText(path, FormatLine(format, args) + Environment.NewLine);
                lines++;
            }
            catch (Exception)
            {
                path = null;
            }
        }

        private static string FormatLine(string format, object[] args)
        {
            string line = String.Format(CultureInfo.InvariantCulture, format, args).Replace('\r', ' ').Replace('\n', ' ');
            return line.Length > MaxLineLength ? line.Substring(0, MaxLineLength) : line;
        }
    }
}
