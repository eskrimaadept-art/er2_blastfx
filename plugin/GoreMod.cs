using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace BlastFX
{
    // Makes room for the gore mods "ER2 Gore Enhanced" (er2.gore) and "BloodWorks" (its ImpactFX part, ER2_ImpactFX): while one is working, BlastFX draws nothing on soldiers (the user's choice).
    // Both take the game's blood away and draw their own from a data file. Without that file there would be no blood at all, so then BlastFX keeps its own hits and says what is wrong.
    static class GoreMod
    {
        const string Id = "er2.gore", BloodWorks = "ER2_ImpactFX";
        static bool _present, _told; static Func<Vector3, bool> _quiet;
        internal static bool Active => _present && Plugin.GoreCompat.Value;

        // Called when effects are set up, by which time every plugin has loaded, and again when the settings are reloaded.
        internal static void Look()
        {
            if (_told) return; _told = true; LookBloodWorks();
            try
            {
                if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(Id, out var info) || info.Instance is not BasePlugin mod) return;
                if (mod.Config.TryGetEntry<bool>("1. General", "Enabled", out var on) && !on.Value) { Plugin.L.LogInfo("Gore mod found, but switched off: soldier hits stay as they are."); return; }
                var asm = mod.GetType().Assembly;
                if (asm.GetType("ER2Gore.BloodFx") == null || asm.GetType("ER2Gore.ImpactQuiet") == null) { Plugin.L.LogWarning($"Gore mod {info.Metadata.Version} is not a version this mod knows: soldier hits stay as they are."); return; }
                var home = Path.Combine(Paths.PluginPath, "ER2Gore"); // the only place it looks
                if (!File.Exists(Path.Combine(home, "ER2Gore.pak")) && !(Directory.Exists(home) && Directory.GetDirectories(home).Length > 0))
                { Plugin.L.LogWarning("Gore mod found, but its ER2Gore.pak is not in " + home + ", so it cannot draw blood or wounds. Move the file there. Until then BlastFX keeps drawing soldier hits."); return; }
                _present = true;
                // Stabs and blows it wants to stay clean. Optional: without it they only show the game's own small effect.
                var m = asm.GetType("ER2Gore.MeleeQuiet")?.GetMethod("On", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Vector3) }, null);
                if (m != null && m.ReturnType == typeof(bool)) _quiet = (Func<Vector3, bool>)Delegate.CreateDelegate(typeof(Func<Vector3, bool>), m);
                Plugin.L.LogInfo($"Gore mod {info.Metadata.Version} found: soldier hits are left to it.{(Plugin.GoreCompat.Value ? "" : " Switched off in the settings.")}");
            }
            catch (Exception e) { _quiet = null; Plugin.L.LogWarning("Could not check for the gore mod: " + e.Message); }
        }

        // BloodWorks swaps the game's flesh effect for the one without blood, resizes that puff and adds its own spray to it, so the puff has to stay visible.
        // Its other parts (wounds, dismemberment, ragdolls) do not touch hit effects: with only those installed, BlastFX keeps drawing soldier hits.
        static void LookBloodWorks()
        {
            try
            {
                if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(BloodWorks, out var info) || info.Instance is not BasePlugin mod) return;
                if (mod.GetType().Assembly.GetType("ER2_ImpactFX.ImpactFXManager_OnEnable_SpawnSpray") == null) { Plugin.L.LogWarning($"BloodWorks ImpactFX {info.Metadata.Version} is not a version this mod knows: soldier hits stay as they are."); return; }
                var home = Path.GetDirectoryName(mod.GetType().Assembly.Location) ?? ""; // it looks right next to its own DLL
                if (!File.Exists(Path.Combine(home, "bw_bloodfxcore"))) { Plugin.L.LogWarning("BloodWorks found, but its file bw_bloodfxcore is not in " + home + ", so it cannot draw blood. Until that is fixed BlastFX keeps drawing soldier hits."); return; }
                _present = true;
                Plugin.L.LogInfo($"BloodWorks ImpactFX {info.Metadata.Version} found: soldier hits are left to it.{(Plugin.GoreCompat.Value ? "" : " Switched off in the settings.")}");
            }
            catch (Exception e) { Plugin.L.LogWarning("Could not check for BloodWorks: " + e.Message); }
        }

        internal static bool Quiet(Vector3 at)
        {
            if (_quiet == null || !Active) return false;
            try { return _quiet(at); } catch (Exception e) { _quiet = null; Plugin.L.LogWarning("Gore mod melee check failed and is off: " + e.Message); return false; }
        }
    }
}
