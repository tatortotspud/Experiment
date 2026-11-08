using System;
using System.Reflection;
using HarmonyLib;
using UnityModManagerNet;

namespace ExperimentMod
{
    public static class Main
    {
        public static UnityModManager.ModEntry Mod { get; private set; }
        private static Harmony harmony;

        // Called by Unity Mod Manager (see EntryMethod in Info.json).
        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            Mod = modEntry;
            harmony = new Harmony(modEntry.Info.Id);
            modEntry.OnToggle = OnToggle;
            modEntry.Logger.Log("ExperimentMod loaded");
            return true;
        }

        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool enabled)
        {
            try
            {
                if (enabled)
                    harmony.PatchAll(Assembly.GetExecutingAssembly());
                else
                    harmony.UnpatchAll(modEntry.Info.Id);
                return true;
            }
            catch (Exception e)
            {
                modEntry.Logger.LogException(e);
                return false;
            }
        }
    }
}
