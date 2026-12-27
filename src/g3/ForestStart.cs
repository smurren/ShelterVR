using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace ShelterVR.G1B
{
    // Only the verified private forest placement arms this one-shot guard.
    // Keep the opening audio and stock state transitions. Skip its repeated
    // intro fade so the normal SaveManager.Start fade runs to completion.
    public static class ForestIntro
    {
        internal static bool Armed;
        public static float WaitThreshold(float original)
        {
            if (!Armed) return original;
            Armed = false;
            Evidence.Write("forest intro frame={0} stock audio threshold={1:R} skipped", Time.frameCount, original);
            return 0f;
        }
    }

    // Development-only. Keep the stock loader, scene, actors and SaveManager.Load.
    internal sealed class ForestStart
    {
        private const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static;
        private readonly Assembly game;
        private readonly object prefs;
        private readonly string file;
        private bool requested, placed;
        internal string Stage = "private save";
        private static readonly Vector3 spawn = new Vector3(58.82f, 26.30f, 207.60f);

        internal ForestStart(Assembly assembly, string run)
        {
            game = assembly;
            // LoadMenuLevel has already read the profile to select the title scene.
            // Isolate the singleton before the first reset, load or gameplay save.
            prefs = game.GetType("ShelterPlayerPrefs", true).GetMethod("get_Get", Fields).Invoke(null, null);
            Type store = game.GetType("ShelterPlayerPrefsSaveToFile", true);
            if (prefs == null || prefs.GetType() != store || !Directory.Exists(run)) throw new InvalidOperationException("Forest save store");
            file = Path.Combine(run, "save.grt");
            if (File.Exists(file)) throw new InvalidOperationException("Expected fresh forest profile");
            store.GetField("APPDATA_LOCATION", Fields).SetValue(null, run);
            CheckSave();
            store.GetMethod("Clear", Fields).Invoke(prefs, null);
            Type loader = game.GetType("LoadMenuLevel", true);
            foreach (UnityObject item in UnityObject.FindObjectsOfType(loader))
            {
                Array logos = (Array)loader.GetField("_logos", Fields).GetValue(item);
                loader.GetField("_currentLogo", Fields).SetValue(item, logos.Length);
            }
            Stage = "menu loading";
            Evidence.Write("forest private save verified, waiting for stock menu");
        }

        private void CheckSave()
        {
            if ((string)prefs.GetType().GetMethod("GetFileName", Fields).Invoke(prefs, null) != file)
                throw new InvalidOperationException("Forest save path changed");
        }

        internal void Enter()
        {
            if (requested || !Application.loadedLevelName.StartsWith("Menu_") ||
                !(bool)game.GetType("LoadMenuLevel", true).GetField("PLAYED", Fields).GetValue(null)) return;
            Stage = "MainMenu.Get";
            Type menu = game.GetType("MainMenu", true);
            Behaviour instance = menu.GetMethod("get_Get", Fields).Invoke(null, null) as Behaviour;
            if (!instance || !instance.enabled) return;
            // Awake publishes the menu before Start registers its entries. Use the
            // registered action so the static callback receives both real arguments.
            Stage = "MainMenu.NewGame registration";
            IList entries = (IList)game.GetType("MenuBase", true).GetField("_entries", Fields).GetValue(instance);
            if (entries == null || entries.Count < 2) return;
            Type entry = game.GetType("MenuEntry", true);
            object action = entries[1];
            if (action == null) throw new InvalidOperationException("Missing New Game entry");
            Delegate callback = entry.GetField("_activate", Fields).GetValue(action) as Delegate;
            if (callback == null || callback.Method.DeclaringType != menu || callback.Method.Name != "NewGame")
                throw new InvalidOperationException("Expected registered MainMenu.NewGame");
            CheckSave();
            requested = true;
            Stage = "MenuEntry.Activate -> MainMenu.NewGame";
            Evidence.Write("forest frame={0} activating New Game menu={1} entry=1", Time.frameCount, instance.GetInstanceID());
            entry.GetMethod("Activate", Fields).Invoke(action, new object[] { instance });
            Stage = "forest loading";
            Evidence.Write("forest New Game returned, waiting for 01_Forest");
        }

        // Called on scene load, before Start consumes the six marker transforms.
        internal void Place()
        {
            if (!requested || placed || Application.loadedLevelName != "01_Forest") return;
            Stage = "01_Forest OnLevelWasLoaded";
            CheckSave();
            Type save = game.GetType("SaveManager", true);
            UnityObject[] managers = UnityObject.FindObjectsOfType(save);
            Type cub = game.GetType("PlayerChild", true);
            UnityObject[] children = UnityObject.FindObjectsOfType(cub);
            Evidence.Write("forest frame={0} scene loaded managers={1} cubs={2} loading={3}", Time.frameCount,
                managers.Length, children.Length, save.GetField("_loadingLevel", Fields).GetValue(null));
            if (managers.Length != 1 || children.Length != 5)
                throw new InvalidOperationException("Expected one SaveManager and five PlayerChild objects");
            Transform mother = (Transform)save.GetField("_playerPosition", Fields).GetValue(managers[0]);
            Transform[] kids = (Transform[])save.GetField("_childPositions", Fields).GetValue(managers[0]);
            if (!mother || kids == null || kids.Length != 5 ||
                Vector3.Distance(mother.position, new Vector3(-75.255f, 13.408f, 137.762f)) > 1f)
                throw new InvalidOperationException("Unexpected forest starts");
            for (int i = 0; i < 5; ++i)
                if (!kids[i]) throw new InvalidOperationException("Missing cub start " + i);
            // The cave starts one cub hungry. Use the fed initial condition of its siblings.
            FieldInfo hunger = cub.GetField("_startHunger", Fields);
            foreach (UnityObject child in children) hunger.SetValue(child, 0f);
            mother.position = spawn;
            mother.rotation = Quaternion.AngleAxis(143.72f, Vector3.up);
            for (int i = 0; i < 5; ++i)
                kids[i].position = spawn + new Vector3(-.18f * i, .03f * i, 1.6f + i * 1.4f);
            ForestIntro.Armed = true;
            placed = true;
            Stage = "waiting for stock gameplay";
            Evidence.Write("forest prepared stock start transforms, cubs={0} position={1}", kids.Length, spawn);
        }

        internal void Verify(Behaviour player)
        {
            Stage = "SaveManager.Load outcome";
            CheckSave();
            if (!placed) throw new InvalidOperationException("Forest start markers were never prepared");
            Stage = "PlayerPhysics.Children";
            IList group = (IList)player.GetType().GetMethod("get_Children", Fields).Invoke(player, null);
            if (group == null || group.Count != 5)
                throw new InvalidOperationException("Expected five registered cubs, got " + (group == null ? "null" : group.Count.ToString()));
            Stage = "outdoor mother";
            CheckActor(player, 8f);
            for (int i = 0; i < group.Count; ++i)
            {
                Stage = "outdoor cub " + i;
                Behaviour child = group[i] as Behaviour;
                CheckActor(child, 16f);
                if (group.IndexOf(child) != i) throw new InvalidOperationException("Duplicate cub registration");
                Stage += " PlayerChild.IsStarving";
                if ((bool)child.GetType().GetMethod("IsStarving", Fields).Invoke(child, null))
                    throw new InvalidOperationException("Unexpected starving cub");
            }
            Stage = "ready";
            Evidence.Write("forest ready frame={0} player={1} cubs={2} private save verified", Time.frameCount, player.transform.position, group.Count);
        }

        private void CheckActor(Behaviour actor, float radius)
        {
            if (!actor || !actor.enabled || !actor.rigidbody)
                throw new InvalidOperationException("Missing actor, disabled behaviour or missing movement body");
            Vector3 actual = actor.transform.position;
            Evidence.Write("forest {0} id={1} position={2}", Stage, actor.GetInstanceID(), actual);
            if (!(Vector3.Distance(actual, spawn) <= radius))
                throw new InvalidOperationException("Outside expected forest area at " + actual);
        }
    }
}
