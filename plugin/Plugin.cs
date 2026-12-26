using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace BlastFX
{
    [BepInPlugin("er2.blastfx", "BlastFX", "0.25.1")]
    public sealed class Plugin : BasePlugin
    {
        internal static ManualLogSource L;
        internal static ConfigEntry<bool> Enabled, HideOriginal, FlashLight, Impacts, SoftEdges, ShowStats, GameFlames, GoreCompat;
        internal static ConfigEntry<float> Size, Density, SmokeLife, SmokeBrightness, FireBrightness, Arcs, ImpactSize, SmokeBudget, TimeBudget, Blood, Clearance;
        internal static ConfigEntry<int> MaxBlasts, Saved;
        internal static ConfigEntry<string> Soil, Skip;
        internal static ConfigEntry<KeyCode> TestKey;
        internal static ConfigFile Cfg;
        internal static readonly Dictionary<string, ConfigEntry<Style>> Styles = new();

        public override void Load()
        {
            L = Log; Cfg = Config;
            Enabled = Config.Bind("General", "Enabled", true, "Replace the game's explosion visuals. Damage, sound and AI are never touched.");
            HideOriginal = Config.Bind("General", "Hide Original Effect", true, "Hide the game's own explosion particles. Off = draw both.");
            Skip = Config.Bind("General", "Keep Original For", "", "Comma-separated effect names to leave alone, e.g. explosion_flak, explosion_ap. Known names: " + string.Join(", ", Profile.All.Keys.Concat(Strike.All.Keys)));
            TestKey = Config.Bind("General", "Test Key", KeyCode.F10, "Reloads this file and plays the next explosion type 30 m in front of you; with Shift held, a burst of bullet impacts where you look (visual only, no damage). None = off.");
            Size = Config.Bind("Look", "Size", 1f, new ConfigDescription("Overall blast size.", new AcceptableValueRange<float>(0.3f, 3f)));
            SmokeLife = Config.Bind("Look", "Smoke Lifetime", 1f, new ConfigDescription("How long smoke and dust hang in the air.", new AcceptableValueRange<float>(0.3f, 4f)));
            SmokeBrightness = Config.Bind("Look", "Smoke Brightness", 1f, new ConfigDescription("Smoke and dirt brightness, on top of the scene's daylight.", new AcceptableValueRange<float>(0.2f, 3f)));
            Clearance = Config.Bind("Look", "Shockwave Clearance", 0.75f, new ConfigDescription("For the third of a second the game's heat-shimmer shockwave lasts, how far dust and dirt beyond the fireball are held in close so the ripple shows, before bursting out. 0 = not at all (as in 0.16), 1 = fully clear.", new AcceptableValueRange<float>(0f, 1f)));
            FireBrightness = Config.Bind("Look", "Fire Brightness", 1.7f, new ConfigDescription("Fireball brightness. Values above 1 feed the game's bloom.", new AcceptableValueRange<float>(0.5f, 6f)));
            Arcs = Config.Bind("Look", "Smoke Arcs", 0f, new ConfigDescription("Pale smoke arcs behind flying fragments. 0 = none (grounded, Squad-like), 1 = many (Defilade-like).", new AcceptableValueRange<float>(0f, 2f)));
            Soil = Config.Bind("Look", "Dirt Colour", "#8C7864", "Colour of thrown earth, #RRGGBB.");
            FlashLight = Config.Bind("Look", "Flash Light", true, "A short light on the surroundings with each blast.");
            SoftEdges = Config.Bind("Look", "Soft Edges", true, "Melt effects into the ground and walls instead of cutting off in a line. Uses the game's own soft particle shader.");
            GameFlames = Config.Bind("Look", "Game Flames", true, "Burning vehicles use the game's own flame pictures, read from your installed game files. Off = the mod's own flames. Needs a restart.");
            Impacts = Config.Bind("Bullet Impacts", "Enabled", true, "Replace bullet impacts on ground, masonry, wood, metal and water, and hits on soldiers.");
            ImpactSize = Config.Bind("Bullet Impacts", "Size", 1f, new ConfigDescription("Bullet impact size. 1 = about 1.5 m of dust for a rifle round; around 0.5 is closer to real life.", new AcceptableValueRange<float>(0.2f, 3f)));
            Blood = Config.Bind("Bullet Impacts", "Blood Mist", 1f, new ConfigDescription("Red mist mixed into the dust when a soldier is hit. 0 = dust only. The game's own gore setting still applies.", new AcceptableValueRange<float>(0f, 2f)));
            GoreCompat = Config.Bind("Bullet Impacts", "Gore Mod Compatibility", true, "With ER2 Gore Enhanced or BloodWorks installed, leave soldier hits to it completely. No effect without them. Off = both draw.");
            foreach (var kv in Profile.All) if (kv.Value.Column > 0 && kv.Key != "explosion_ap" && kv.Key != "plane_crash")
                Styles[kv.Key] = Config.Bind("Explosion Styles", kv.Key, kv.Value.Style, "Mortar = tall column. Artillery = wide black fan with fire and rolling dust. Grenade = dark smoke over low pale dust. HighExplosive = compact, violent burst with shrapnel. Fireball = burning fuel and black smoke.");
            // Grenades had no style of their own before 0.6; move the old default over once.
            Saved = Config.Bind("General", "Settings Version", 0, "Used by the mod to update old settings. Leave alone.");
            if (Saved.Value < 6) { if (Styles["explosion_grenade"].Value == Style.Mortar) Styles["explosion_grenade"].Value = Style.Grenade; Saved.Value = 6; }
            if (Saved.Value < 7) { if (Styles["explosion_medium"].Value == Style.Artillery) Styles["explosion_medium"].Value = Style.HighExplosive; Saved.Value = 7; } // tank HE got its own look in 0.7
            Density = Config.Bind("Performance", "Debris Density", 1f, new ConfigDescription("Amount of sparks, clods, dust and smoke arcs.", new AcceptableValueRange<float>(0.1f, 2f)));
            MaxBlasts = Config.Bind("Performance", "Full Detail Blasts", 24, new ConfigDescription("Explosions within six seconds before small debris is thinned out.", new AcceptableValueRange<int>(4, 64)));

            SmokeBudget = Config.Bind("Performance", "Smoke Overlap", 9f, new ConfigDescription("How many screens' worth of overlapping smoke to allow before thinning it. Lower this if your GPU struggles in heavy smoke.", new AcceptableValueRange<float>(2f, 30f)));
            TimeBudget = Config.Bind("Performance", "Time Budget", 1f, new ConfigDescription("Milliseconds of CPU time per frame before effects are simplified.", new AcceptableValueRange<float>(0.3f, 4f)));
            ShowStats = Config.Bind("Performance", "Log Stats", false, "Write timing to the BepInEx log every five seconds while effects are visible.");

            var h = new Harmony("er2.blastfx"); int hooks = 0;
            hooks += Hook(h, "_PlayImpactEffect_b__", typeof(ResourcesManager), nameof(Hooks.Impact));
            hooks += Hook(h, "_PlayExplosionVfx_b__", typeof(MovableVehicle), nameof(Hooks.Vehicle));
            Hook(h, "_PlayDestroyedVehicleSmokeVfx_b__", typeof(MovableVehicle), nameof(Hooks.Wreck));
            try { h.Patch(typeof(ResourcesManager).GetMethod("PlayImpactEffect"), prefix: new HarmonyMethod(typeof(Hooks), nameof(Hooks.Request))); }
            catch (Exception e) { L.LogWarning("Water detection is off: " + e.Message); }
            try { h.Patch(typeof(BulletData).GetMethod("GetExplosionrenderDistance"), postfix: new HarmonyMethod(typeof(Hooks), nameof(Hooks.Round))); }
            catch (Exception e) { L.LogDebug("Shell logging is off: " + e.Message); }
            try { h.Patch(typeof(VehiclePlane).GetMethod("Explode", Type.EmptyTypes), prefix: new HarmonyMethod(typeof(Hooks), nameof(Hooks.PlaneDown))); }
            catch (Exception e) { L.LogWarning("Plane fireballs are off: " + e.Message); }
            try { h.Patch(typeof(MovableVehicle).GetMethod("PlayExplosionVfx"), prefix: new HarmonyMethod(typeof(Hooks), nameof(Hooks.PartHit))); }
            catch (Exception e) { L.LogWarning("Cannot tell vehicle parts apart: " + e.Message); }
            if (hooks == 0) { L.LogError("No explosion hooks found: the game was probably updated. Original effects stay in place."); return; }
            Runner.Unpack(); AddComponent<Runner>();
            L.LogInfo($"Ready, {hooks} hook(s).");
        }

        // The callbacks have compiler-generated names that can shift between game updates, so find them by prefix.
        static int Hook(Harmony h, string prefix, Type owner, string postfix)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            int n = 0;
            foreach (var t in new[] { owner }.Concat(owner.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
                foreach (var m in t.GetMethods(F).Where(m => m.Name.StartsWith(prefix, StringComparison.Ordinal)))
                    try { h.Patch(m, postfix: new HarmonyMethod(typeof(Hooks), postfix)); n++; }
                    catch (Exception e) { L.LogError($"Could not hook {t.Name}.{m.Name}: {e.Message}"); }
            if (n == 0) L.LogWarning($"{owner.Name}: {prefix}* not found.");
            return n;
        }
    }

    static class Hooks
    {
        // The game says whether a hit is on water only when it asks for the effect, so note the spot until the effect arrives.
        static readonly Vector3[] _wet = new Vector3[64]; static readonly float[] _wetAt = new float[64]; static int _wetNext;
        public static void Request(Vector3 __0, bool __3)
        {
            if (!__3) return; int i = _wetNext++ & 63; _wet[i] = __0; _wetAt[i] = Time.time + 1f;
        }
        static bool OnWater(Vector3 p)
        {
            float now = Time.time; for (int i = 0; i < 64; i++) if (_wetAt[i] > 0 && Mathf.Abs(now + 1f - _wetAt[i]) < 3f && (_wet[i] - p).sqrMagnitude < 0.25f) return true;
            return false;
        }

        // One log line per shell type, so explosion names can be matched to guns.
        static readonly HashSet<string> _rounds = new(), _names = new(); static readonly HashSet<IntPtr> _seen = new();
        public static void Round(BulletData __instance)
        {
            try { if (_seen.Count > 2000 || !_seen.Add(__instance.Pointer)) return; var n = __instance.explosion_particle_prefab; if (string.IsNullOrEmpty(n)) return; var key = $"{n} calibre {__instance.caliber:0.#} {__instance.shellType}"; if (_rounds.Count < 80 && _rounds.Add(key)) Plugin.L.LogInfo("Shell uses " + key); } catch { }
        }

        static PropertyInfo _name;
        public static void Impact(object __instance, GameObject __0)
        {
            try { _name ??= __instance.GetType().GetProperty("impact_prefab_name"); Handle(__0, _name?.GetValue(__instance) as string); }
            catch (Exception e) { Runner.Fail("impact", e); }
        }
        // Which part of a vehicle is blowing up: noted when the game asks for the effect, used when the effect arrives a moment later.
        static readonly Transform[] _part = new Transform[16]; static readonly string[] _partLook = new string[16]; static readonly float[] _partAt = new float[16]; static int _partNext;
        public static void PartHit(InternalVehiclePart __0)
        {
            try
            {
                if (__0 == null) return; int i = _partNext++ & 15; _part[i] = __0.transform; _partAt[i] = Time.time; var part = __0.part;
                _partLook[i] = part == VehicleInternalPart.fuelTank ? "vehicle_fuel" : part == VehicleInternalPart.hull ? "Explosion_vehicle_big" : "vehicle_engine";
                if (_names.Add("part " + part)) Plugin.L.LogInfo($"Vehicle part blew up: {part}, shown as {_partLook[i]}");
            }
            catch (Exception e) { Runner.Fail("vehicle part", e); }
        }
        // The game's own burning effect on knocked-out vehicles. It is left as it is; ours only makes room for it.
        public static void Wreck(GameObject __0, float __1)
        {
            try { if (__0 == null) return; if (_names.Add("wreck " + __0.name)) Plugin.L.LogInfo($"The game's own wreck effect: {__0.name}, {__1:0} s"); if (__0.name.Contains("fire", StringComparison.OrdinalIgnoreCase)) Runner.Wreck(__0.transform.position, __1); } // some wrecks only smoke
            catch (Exception e) { Runner.Fail("wreck", e); }
        }
        public static void Vehicle(object __instance, GameObject __0, string __1)
        {
            try
            {
                if (__0 == null) return; var at = __0.transform.position;
                var owner = __instance as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase; if (owner?.TryCast<VehiclePlane>() != null) { NotePlane(at); Handle(__0, __1); return; }
                int best = -1; float near = 36f;
                for (int i = 0; i < 16; i++) { if (_partLook[i] == null || Time.time - _partAt[i] > 3f || _part[i] == null) continue; float d = (_part[i].position - at).sqrMagnitude; if (d < near) { near = d; best = i; } }
                Handle(__0, __1, best < 0 ? "Explosion_vehicle_big" : _partLook[best], best < 0 ? owner?.TryCast<MovableVehicle>()?.transform : _part[best]); // never the effect itself: it is reused elsewhere, and the fire would jump there with it
            }
            catch (Exception e) { Runner.Fail("vehicle", e); }
        }

        // Planes blow up with the same effect names as bombs and shells, so note where one went up and swap what appears there.
        static Vector3 _plane; static float _planeUntil = -1, _planeDrawn = -10; static Vector3 _planeDrawnAt;
        static void NotePlane(Vector3 at) { _plane = at; _planeUntil = Time.time + 1f; }
        public static void PlaneDown(VehiclePlane __instance)
        {
            try { NotePlane(__instance.transform.position); } catch (Exception e) { Runner.Fail("plane", e); }
        }
        static bool FromPlane(string name, Vector3 at) => Time.time <= _planeUntil && (at - _plane).sqrMagnitude < 225f && (name is "explosion_medium" or "explosion_big" or "explosion_huge" or "Explosion_vehicle_big");

        static bool Steel(string name, Transform fx) => name switch
        {
            "explosion_ap" or "explosion_small" => Runner.Plate(fx, 1f),
            "explosion_medium" => Runner.Plate(fx, 1f, true),
            "explosion_big" => Runner.Plate(fx, 2.2f, true),
            "explosion_huge" => Runner.Plate(fx, 3f, true),
            _ => false
        };

        static void Handle(GameObject go, string name, string look = null, Transform rider = null)
        {
            if (go == null || string.IsNullOrEmpty(name)) return;
            if (name.Contains("smoke", StringComparison.OrdinalIgnoreCase)) { if (_names.Add(name)) Plugin.L.LogInfo("Tracking smoke from " + name); Runner.TrackSmoke(go); return; }
            Strike k = null; if (!Profile.All.TryGetValue(name, out var p) && !Strike.All.TryGetValue(name, out k)) { if (_names.Count < 60 && _names.Add(name)) Plugin.L.LogInfo("Leaving alone effect " + name); return; }
            if (_names.Count < 60 && _names.Add(name)) Plugin.L.LogInfo("First use of effect " + name);
            var at = go.transform.position; bool on = !Skipped(name) && (look == null || !Skipped(look)), drawn = false;
            try {
            if (on && p != null && FromPlane(name, at) && !Skipped("plane_crash") && !OnWater(at))
            {
                if (_names.Add("plane_crash")) Plugin.L.LogInfo("First plane fireball, in place of " + name);
                p = Profile.All["plane_crash"];
                // One crash can ask for several effects at once; a single fireball covers them.
                if (Time.time - _planeDrawn < 1.5f && (at - _planeDrawnAt).sqrMagnitude < 400f) { drawn = Plugin.Enabled.Value; return; }
                _planeDrawn = Time.time; _planeDrawnAt = at;
            }
            else if (look != null && p != null) p = Profile.All[look];
            // A plain shell (not a plane crash or a vehicle blowing up, which were given their own look above) that struck a vehicle: no earth.
            bool shell = p != null && p == Profile.All.GetValueOrDefault(name);
            if (on && p != null) on = Plugin.Enabled.Value && (OnWater(at) ? Runner.Plume(p, at) : shell && (Steel(name, go.transform) || Runner.Wall(p, go.transform)) || Runner.Blast(p, at, rider));
            else if (on) on = Plugin.Impacts.Value && Runner.Bullet(k, go.transform, OnWater(at));
            drawn = on; if (on && p != null) Pairs(name, at);
            } finally { Original(go, drawn && Plugin.HideOriginal.Value, name); } // also after an error: a reused effect hidden earlier must come back
        }

        // A log line when a different explosion follows close to a mortar or artillery shell: shows whether the game itself asks for a second one.
        static string _lastShell; static Vector3 _lastShellAt; static float _lastShellTime = -10;
        static void Pairs(string name, Vector3 at)
        {
            float gap = Time.time - _lastShellTime, d = (at - _lastShellAt).magnitude;
            if (_lastShell != null && gap < 2f && d < 25f && name != _lastShell && _names.Count < 90 && _names.Add("pair " + _lastShell + name)) Plugin.L.LogInfo($"{name} drawn {gap:0.00} s after {_lastShell}, {d:0.0} m away");
            if (name is "explosion_mortar" or "explosion_big" or "explosion_huge") { _lastShell = name; _lastShellAt = at; _lastShellTime = Time.time; }
        }

        static string _skipText; static readonly HashSet<string> _skip = new(StringComparer.OrdinalIgnoreCase);
        static bool Skipped(string name)
        {
            var t = Plugin.Skip.Value ?? "";
            if (t != _skipText) { _skipText = t; _skip.Clear(); foreach (var s in t.Split(',')) if (s.Trim().Length > 0) _skip.Add(s.Trim()); }
            return _skip.Contains(name);
        }

        // Effects are pooled and reused, so look their parts up once and remember exactly which ones we switched off.
        sealed class Parts { public ParticleSystemRenderer[] All; public bool[] Off; public bool Hidden; }
        static readonly Dictionary<int, Parts> _parts = new();
        static void Original(GameObject go, bool hide, string name = null)
        {
            int id = go.GetInstanceID();
            if (!_parts.TryGetValue(id, out var p) || (p.All.Length > 0 && p.All[0] == null))
            {
                if (!hide) return; if (_parts.Count > 1500) Forget();
                // The game's heat-shimmer shockwave (renderers named Distortion or Heat Distorsion Bubble, in every explosion) is left on: it only bends the picture behind it, and ours has nothing like it.
                _parts[id] = p = new Parts { All = go.GetComponentsInChildren<ParticleSystemRenderer>(true).Where(r => !(r.gameObject.name.StartsWith("Distortion", StringComparison.Ordinal) || r.gameObject.name.Contains("Distorsion", StringComparison.Ordinal))).ToArray() }; p.Off = new bool[p.All.Length];
            }
            if (!hide && !p.Hidden) return; p.Hidden = hide;
            for (int i = 0; i < p.All.Length; i++)
            {
                var r = p.All[i]; if (r == null) continue;
                if (hide) { if (r.enabled) { r.enabled = false; p.Off[i] = true; } } else if (p.Off[i]) { r.enabled = true; p.Off[i] = false; }
            }
        }
        // Drop entries whose objects the game has destroyed; keep the rest, or their renderers could never be restored.
        static void Forget() { foreach (var k in _parts.Where(x => x.Value.All.Length == 0 || x.Value.All[0] == null).Select(x => x.Key).ToList()) _parts.Remove(k); }
    }
}
