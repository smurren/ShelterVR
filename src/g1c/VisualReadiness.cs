using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    internal sealed class VisualReadiness
    {
        private readonly FieldInfo manager, opacity, fadeToColor, fadeDelay, fadeTime, fadeColor,
            fadeTexture, ignoreFrame, tutorialQueue, tutorialTime, tutorialStartTime, tutorialTexture,
            saveLoading, nurtureTimer, menuAlpha;
        private readonly Type saveType, menuType;

        internal VisualReadiness(Assembly game)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic;
            Type tutorial = game.GetType("TutorialManager", true);
            manager = tutorial.GetField("_tutorialManager", fields);
            opacity = tutorial.GetField("_whiteFade", fields);
            fadeToColor = tutorial.GetField("_fadeToWhite", fields);
            fadeDelay = tutorial.GetField("_fadeDelay", fields);
            fadeTime = tutorial.GetField("_fadeTime", fields);
            fadeColor = tutorial.GetField("_fadeColor", fields);
            fadeTexture = tutorial.GetField("_fadeTexture", fields);
            ignoreFrame = tutorial.GetField("_ignoreFrame", fields);
            tutorialQueue = tutorial.GetField("_tutorialQueue", fields);
            Type entry = game.GetType("Tutorial", true);
            tutorialTime = entry.GetField("_time", fields);
            tutorialStartTime = entry.GetField("_startTime", fields);
            tutorialTexture = entry.GetField("_tutorialTexture", fields);
            saveType = game.GetType("SaveManager", true);
            saveLoading = saveType.GetField("_isLoading", fields);
            nurtureTimer = saveType.GetField("_nurtureTimer", fields);
            menuType = game.GetType("MenuBase", true);
            menuAlpha = menuType.GetField("_alpha", fields);
            foreach (FieldInfo field in new[] { manager, opacity, fadeToColor, fadeDelay, fadeTime, fadeColor,
                fadeTexture, ignoreFrame, tutorialQueue, tutorialTime, tutorialStartTime, tutorialTexture,
                saveLoading, nurtureTimer, menuAlpha })
                if (field == null)
                    throw new InvalidOperationException("Unexpected stock visual readiness field.");
        }

        internal sealed class Snapshot
        {
            internal int ManagerId, TextureId, Tutorials, HeadTextureId, SaveManagers, LoadingManagers, Menus;
            internal bool ManagerActive, FadingToColor, IgnoreFrame;
            internal float Opacity, Delay, Duration, NurtureTimer, MenuAlpha, HeadTime, HeadStartTime;
            internal Color Color;

            internal bool Clear
            {
                get
                {
                    return VisualGate.IsClear(ManagerActive, Opacity, FadingToColor, Delay, IgnoreFrame,
                        Tutorials, LoadingManagers != 0 || NurtureTimer > 0f, MenuAlpha);
                }
            }

            internal string Blocker
            {
                get
                {
                    return VisualGate.Blocker(ManagerActive, Opacity, FadingToColor, Delay, IgnoreFrame,
                        Tutorials, LoadingManagers != 0 || NurtureTimer > 0f, MenuAlpha);
                }
            }

            internal void Record(string stage)
            {
                Evidence.Write("fade-state stage={0} frame={1} manager={2} active={3} opacity={4:R} towardColor={5} delay={6:R} duration={7:R} ignoreFrame={8} color={9:R},{10:R},{11:R},{12:R} texture={13} tutorials={14}",
                    stage, Time.frameCount, ManagerId, ManagerActive, Opacity, FadingToColor, Delay,
                    Duration, IgnoreFrame, Color.r, Color.g, Color.b, Color.a, TextureId, Tutorials);
                Evidence.Write("gui-state stage={0} saveManagers={1} loading={2} nurtureTimer={3:R} menus={4} maxMenuAlpha={5:R} clear={6}",
                    stage, SaveManagers, LoadingManagers, NurtureTimer, Menus, MenuAlpha, Clear);
                Evidence.Write("tutorial-state stage={0} count={1} headRemaining={2:R} headStart={3:R} headTexture={4} timeScale={5:R} deltaTime={6:R}",
                    stage, Tutorials, HeadTime, HeadStartTime, HeadTextureId, Time.timeScale, Time.deltaTime);
            }
        }

        internal Snapshot Sample()
        {
            var result = new Snapshot { Tutorials = -1, HeadTime = Single.NaN, HeadStartTime = Single.NaN };
            var tutorial = manager.GetValue(null) as Behaviour;
            if (tutorial)
            {
                result.ManagerId = tutorial.GetInstanceID();
                result.ManagerActive = tutorial.enabled && tutorial.gameObject.active;
                result.Opacity = (float)opacity.GetValue(tutorial);
                result.FadingToColor = (bool)fadeToColor.GetValue(tutorial);
                result.Delay = (float)fadeDelay.GetValue(tutorial);
                result.Duration = (float)fadeTime.GetValue(tutorial);
                result.Color = (Color)fadeColor.GetValue(tutorial);
                result.IgnoreFrame = (bool)ignoreFrame.GetValue(tutorial);
                var texture = fadeTexture.GetValue(tutorial) as Texture;
                result.TextureId = texture ? texture.GetInstanceID() : 0;
                var queue = tutorialQueue.GetValue(tutorial) as IList;
                result.Tutorials = queue == null ? -1 : queue.Count;
                if (queue != null && queue.Count > 0 && queue[0] != null)
                {
                    object head = queue[0];
                    result.HeadTime = (float)tutorialTime.GetValue(head);
                    result.HeadStartTime = (float)tutorialStartTime.GetValue(head);
                    var headTexture = tutorialTexture.GetValue(head) as Texture;
                    result.HeadTextureId = headTexture ? headTexture.GetInstanceID() : 0;
                }
            }
            foreach (UnityObject item in UnityObject.FindObjectsOfType(saveType))
            {
                var script = item as Behaviour;
                if (!script || !script.enabled)
                    continue;
                result.SaveManagers++;
                if ((bool)saveLoading.GetValue(script))
                    result.LoadingManagers++;
                result.NurtureTimer = Mathf.Max(result.NurtureTimer, (float)nurtureTimer.GetValue(script));
            }
            foreach (UnityObject item in UnityObject.FindObjectsOfType(menuType))
            {
                var script = item as Behaviour;
                if (!script || !script.enabled)
                    continue;
                result.Menus++;
                // MenuBase.OnGUI draws whenever _alpha is nonzero.
                result.MenuAlpha = Mathf.Max(result.MenuAlpha, Mathf.Abs((float)menuAlpha.GetValue(script)));
            }
            return result;
        }
    }
}
