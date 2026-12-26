using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Num = System.Numerics;

namespace BlastFX
{
    // Feeds the effect simulation and hands its output to the engine in distance layers.
    public sealed class Runner : MonoBehaviour
    {
        public Runner(IntPtr p) : base(p) { }

        static readonly BlastCore Core = new BlastCore();
        static bool _ready, _broken; static int _errors, _test;
        static GameObject _root; static Texture2D _tex;
        static readonly Light[] _lights = new Light[4]; static readonly float[] _lit = new float[4], _peak = new float[4]; static int _nextLight;
        static Num.Vector3 _soil = new(0.26f, 0.19f, 0.13f);

        internal static void Fail(string where, Exception e)
        {
            if (_errors++ < 5) Plugin.L.LogError($"{where}: {e}");
            if (_errors == 200) { _broken = true; if (_root != null) _root.SetActive(false); Plugin.L.LogError("Too many errors; switched off until restart. Original effects are back."); }
        }

        // ------------------------------------------------------------------ setup

        // Unpacking the textures takes a while, so it starts on another thread as soon as the plugin loads. Plain .NET only: no game calls.
        static string _flames; static System.Threading.Tasks.Task<(int, int, byte[])> _unpacked; static bool _waited;
        internal static void Unpack()
        {
            if (_unpacked != null) return; bool borrow = Plugin.GameFlames.Value; string folder = Path.Combine(BepInEx.Paths.GameDataPath, "StreamingAssets", "CorvoBundles");
            _unpacked = System.Threading.Tasks.Task.Run(() =>
            {
                using (var f = typeof(Runner).Assembly.GetManifestResourceStream("flow.bin")) BlastCore.LoadFlow(f);
                using var t = typeof(Runner).Assembly.GetManifestResourceStream("atlas.tex"); var r = new BinaryReader(t); int w = r.ReadInt32(), h = r.ReadInt32(), len = r.ReadInt32(); var raw = new byte[len];
                using var z = new ZLibStream(t, CompressionMode.Decompress); int got = 0, k; while (got < len && (k = z.Read(raw, got, len - got)) > 0) got += k;
                if (got != len) throw new InvalidDataException("expected " + len + " bytes, got " + got);
                if (w != 8192 || h != 8192) throw new InvalidDataException("atlas is " + w + "x" + h + ", expected 8192x8192");
                // The extra row at the bottom holds the game's two flames (when allowed and readable) and the mod's two plumes.
                byte[] fire = null, smoke = null; byte[][] art = { null, null, null, null };
                if (!borrow) _flames = "Using the mod's own flames (Game Flames is off).";
                else try
                {
                    // The flames come from the player's own game files; nothing of the game's is included in the mod.
                    var found = GameArt.Load(folder, GameArt.Bundles, GameArt.Flames, out var bad);
                    if (bad == null) { fire = found[0]; smoke = found[1]; _flames = "Using the game's own flame pictures."; }
                    else _flames = "The game's flame pictures could not be read (" + bad + "); using the mod's own flames.";
                }
                catch (Exception e) { _flames = "The game's flame pictures could not be read (" + e.Message + "); using the mod's own flames."; }
                art[0] = fire; art[1] = smoke; byte[] plume = null;
                try
                {
                    using var p = typeof(Runner).Assembly.GetManifestResourceStream("plume.bin"); using var pz = new ZLibStream(p, CompressionMode.Decompress); using var ms = new MemoryStream(); pz.CopyTo(ms); var b = ms.ToArray();
                    int one = 0; for (int q = 2048; q >= 1; q /= 2) one += Math.Max(1, q / 4) * Math.Max(1, q / 4) * 16; // one 2048x2048 DXT5 picture with all its mips
                    if (b.Length != one * 2 + 64 * 81 * 8 + 64 * 8) throw new InvalidDataException("plume.bin has the wrong size: " + b.Length);
                    art[2] = b.AsSpan(0, one).ToArray(); art[3] = b.AsSpan(one, one).ToArray(); plume = b.AsSpan(one * 2).ToArray(); _flames += " Artillery plumes loaded.";
                }
                catch (Exception e) { art[2] = art[3] = null; _flames += " Artillery plumes could not be read (" + e.Message + ")."; }
                if (fire == null && plume == null) return (w, h, raw);
                var wide = GameArt.Extend(raw, art); BlastCore.UseArt(art, plume); return (w, 10240, wide);
            });
        }

        static bool Setup()
        {
            if (_broken) return false;
            if (_ready && _root != null) return true;
            var clock = Stopwatch.StartNew(); var plain = Shader.Find("Sprites/Default");
            if (plain == null) { _broken = true; Plugin.L.LogError("Sprites/Default shader is missing; original effects stay in place."); return false; }
            if (_tex == null)
            {
                Unpack(); if (!_unpacked.IsCompleted) _waited = true;
                int w, h; byte[] raw; try { (w, h, raw) = _unpacked.GetAwaiter().GetResult(); } catch (Exception e) { _broken = true; _unpacked = null; Plugin.L.LogError("Effect atlas is damaged; original effects stay in place. " + e.Message); return false; }
                int len = raw.Length;
                {
                    _tex = new Texture2D(w, h, TextureFormat.DXT5, true) { name = "BlastFX atlas", hideFlags = HideFlags.HideAndDontSave };
                    var pin = System.Runtime.InteropServices.GCHandle.Alloc(raw, System.Runtime.InteropServices.GCHandleType.Pinned);
                    try { _tex.LoadRawTextureData(pin.AddrOfPinnedObject(), len); } finally { pin.Free(); }
                    _tex.wrapMode = TextureWrapMode.Clamp; _tex.filterMode = FilterMode.Trilinear; _tex.Apply(false, true); _unpacked = null; // lets the unpacked copy be freed
                }
            }
            _root = new GameObject("BlastFX") { hideFlags = HideFlags.HideAndDontSave }; DontDestroyOnLoad(_root); Array.Clear(_slots, 0, _slots.Length);
            _plain = plain; Materials(null);
            for (int i = 0; i < _lights.Length; i++)
            {
                var g = new GameObject("BlastFX light") { hideFlags = HideFlags.HideAndDontSave }; DontDestroyOnLoad(g);
                var l = g.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.68f, 0.36f); l.shadows = LightShadows.None; l.enabled = false; _lights[i] = l; _lit[i] = -10;
            }
            Settings(); _ready = true; Plugin.L.LogInfo($"Effect atlas {_tex.width}x{_tex.height} loaded in {clock.ElapsedMilliseconds} ms{(_waited ? " (waited for unpacking)" : "")}. {_flames}"); return true;
        }

        static void Settings()
        {
            Core.SizeMul = Plugin.Size.Value; Core.Density = Plugin.Density.Value; Core.SmokeLife = Plugin.SmokeLife.Value; Core.FireGain = Plugin.FireBrightness.Value; BlastCore.GapFloor = 1 - Plugin.Clearance.Value; Core.MaxBlasts = Plugin.MaxBlasts.Value; Core.Arcs = Plugin.Arcs.Value; Core.SmokeBudget = Plugin.SmokeBudget.Value;
            if (ColorUtility.TryParseHtmlString(Plugin.Soil.Value.Trim(), out var c)) { var l = c.linear; _soil = new Num.Vector3(l.r, l.g, l.b); }
            else Plugin.L.LogWarning("Dirt Colour is not a valid #RRGGBB value; keeping the previous one.");
            Core.Blood = Plugin.Blood.Value; foreach (var kv in Plugin.Styles) Profile.All[kv.Key].Style = kv.Value.Value;
            _nextLook = 0; GoreMod.Look();
        }

        // ------------------------------------------------------------------ materials

        // The game's own vehicle explosion carries Unity's soft premultiplied particle shader. Borrow it once the bundle is in memory.
        const string SoftName = "Legacy Shaders/Particles/Alpha Blended Premultiply", Carrier = "Explosion_vehicle_big", Bundle = "er2fxs";
        static Shader _plain, _softShader; static bool _soft, _depth, _told; static AssetBundleRequest _request; static float _nextLook;
        static readonly Material[] _mats = new Material[Layers.Classes]; static readonly float[] Fade = { 0, 3f, 1.2f, 0.4f }; // 1 / metres over which an effect melts into a surface

        static void Materials(Shader soft)
        {
            for (int i = 0; i < _mats.Length; i++)
            {
                if (_mats[i] != null) UnityEngine.Object.Destroy(_mats[i]);
                var m = new Material(soft != null ? soft : _plain) { name = "BlastFX " + (Soft)i, hideFlags = HideFlags.HideAndDontSave, mainTexture = _tex, renderQueue = 3000 }; // same queue as the game's smoke
                if (soft != null && i > 0 && _depth) { m.EnableKeyword("SOFTPARTICLES_ON"); m.SetFloat("_InvFade", Fade[i]); } else m.DisableKeyword("SOFTPARTICLES_ON");
                _mats[i] = m;
            }
            _softShader = soft; _soft = soft != null; Core.SoftEdges = _soft && _depth;
            for (int i = 0; i < _slots.Length; i++) if (_slots[i] != null) _slots[i].Renderer.sharedMaterial = _mats[i % Layers.Classes];
        }

        static void LookForSoftShader(Camera cam)
        {
            if (Time.unscaledTime < _nextLook) return; _nextLook = Time.unscaledTime + 2f;
            bool depth = Plugin.SoftEdges.Value && HasDepth(cam);
            if (_soft && _softShader == null) { _request = null; Materials(null); } // the game unloaded its bundle
            if (_soft) { if (depth != _depth) { _depth = depth; Materials(_softShader); } return; }
            _depth = depth;
            if (_request == null)
            {
                if (!ItemsDatabase.IsAssetBundleLoaded(Bundle)) return;
                var b = ItemsDatabase.GetAssetBundle(Bundle, null); if (b == null) return; _request = b.LoadAssetAsync(Carrier); _nextLook = Time.unscaledTime + 0.25f; return;
            }
            if (!_request.isDone) { _nextLook = Time.unscaledTime + 0.25f; return; }
            var go = _request.asset == null ? null : _request.asset.TryCast<GameObject>(); Shader found = null;
            if (go != null) foreach (var r in go.GetComponentsInChildren<ParticleSystemRenderer>(true)) foreach (var m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name == SoftName) found = m.shader;
            if (found != null && found.isSupported) { Materials(found); Plugin.L.LogInfo(_depth ? "Soft edges on." : "Soft shader found, but scene depth is off in the game's graphics settings; using terrain fitting only."); }
            else { if (!_told) Plugin.L.LogWarning("The game's soft particle shader was not found; effects keep hard edges where they touch the ground."); _told = true; _request = null; _nextLook = Time.unscaledTime + 60f; }
        }
        static bool HasDepth(Camera cam)
        {
            try { var a = UniversalRenderPipeline.asset; if (a != null && a.supportsCameraDepthTexture) return true; } catch { }
            try { var d = cam.GetComponent<UniversalAdditionalCameraData>(); return d != null && d.requiresDepthTexture; } catch { return false; }
        }

        // ------------------------------------------------------------------ events from the game

        static float Away(Vector3 at) { var cam = Cam(); return cam == null ? 50 : Vector3.Distance(cam.transform.position, at); }

        // Fires on vehicles follow them: each entry ties a burning spot to the part it sits on.
        sealed class Ride { public Transform On; public Vector3 From; public Anchor A; public float Until; }
        static readonly List<Ride> _rides = new(); static readonly List<(Vector3, float)> _wrecks = new();
        // The game has lit its own fire on this wreck: thin ours out so the two make one fire.
        internal static void Wreck(Vector3 at, float seconds)
        {
            for (int i = _wrecks.Count - 1; i >= 0; i--) if (Time.time >= _wrecks[i].Item2) _wrecks.RemoveAt(i);
            if (_wrecks.Count < 64) _wrecks.Add((at, Time.time + Mathf.Clamp(seconds, 5f, 120f)));
            foreach (var r in _rides) if (r.On != null && (r.On.position - at).sqrMagnitude < 36f) r.A.Shared = true;
        }
        static void Carry()
        {
            for (int i = _rides.Count - 1; i >= 0; i--)
            {
                var r = _rides[i]; if (Time.time > r.Until || r.On == null) { _rides.RemoveAt(i); continue; } // a vanished vehicle leaves its fire where it last was
                r.A.Offset = N(r.On.position - r.From);
            }
        }

        internal static bool Blast(Profile p, Vector3 at, Transform on = null)
        {
            if (!Setup()) return false; Anchor anchor = null;
            if (on != null && _rides.Count < 32) { anchor = new Anchor(); _rides.Add(new Ride { On = on, From = on.position, A = anchor, Until = Time.time + 15f }); foreach (var (spot, until) in _wrecks) if (Time.time < until && (spot - at).sqrMagnitude < 36f) anchor.Shared = true; }
            float dist = Away(at);
            // Only throw earth when there is a surface close below; air bursts stay clean.
            bool ground = p.Clods > 0 && Physics.Raycast(at + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 1.2f + p.Radius * 0.35f, -5, QueryTriggerInteraction.Ignore) && Put(hit, ref at);
            Land land = null;
            if (ground && p.Column > 3 && dist < 400)
            {
                var c = at; float R = p.Column * 0.62f * Plugin.Size.Value;
                land = new Land(R, (dx, dz) =>
                {
                    // Start low so roofs and trees above do not count as ground; look higher only for rising slopes.
                    if (Physics.Raycast(c + new Vector3(dx, R * 0.35f, dz), Vector3.down, out RaycastHit h, R * 1.85f, -5, QueryTriggerInteraction.Ignore)) return h.point.y - c.y;
                    if (Physics.Raycast(c + new Vector3(dx, R * 1.2f, dz), Vector3.down, out h, R * 0.85f, -5, QueryTriggerInteraction.Ignore)) return h.point.y - c.y;
                    return float.NaN;
                });
            }
            Core.Spawn(p, N(at), ground, _soil, Time.time, dist, land, anchor); Light(p, at, Vector3.up, dist); return true;
        }
        static void Light(Profile p, Vector3 at, Vector3 off, float dist)
        {
            if (Plugin.FlashLight.Value && dist < 150)
            {
                int i = _nextLight++ % _lights.Length; var l = _lights[i]; if (l != null) { l.transform.position = at + off * p.Radius * 0.5f; l.range = p.Radius * 7f; _peak[i] = (3f + p.Radius) * Mathf.Max(0.7f, p.Fire); _lit[i] = Time.time; l.enabled = true; }
            }
        }

        // Did this shell strike a vehicle? The nearest surface around the effect decides, so a shell landing beside a tank still throws earth.
        static readonly Dictionary<int, bool> _steel = new(); static bool _plateTold, _smashTold;
        static bool IsArmour(Collider c)
        {
            if (c == null) return false; int id = c.GetInstanceID(); if (_steel.TryGetValue(id, out bool t)) return t;
            if (_steel.Count > 4000) _steel.Clear(); return _steel[id] = c.GetComponentInParent<VehicleDamagablePart>() != null || c.GetComponentInParent<Vehicle>() != null;
        }
        static bool OnArmour(Transform fx, out RaycastHit plate)
        {
            plate = default; float best = 0.45f; bool steel = false; var at = fx.position;
            for (int i = 0; i < 9; i++)
            {
                var axis = i switch { 0 => fx.up, 1 => fx.forward, 2 => -fx.forward, 3 => Vector3.up, 4 => Vector3.right, 5 => Vector3.left, 6 => Vector3.forward, 7 => Vector3.back, _ => Vector3.down };
                if (!Physics.Raycast(at + axis * 0.5f, -axis, out RaycastHit hit, 0.95f, -5, QueryTriggerInteraction.Ignore) || Vector3.Dot(hit.normal, axis) < 0.2f) continue;
                float d = Vector3.Distance(hit.point, at); if (d >= best - 0.02f) continue; best = d; plate = hit; steel = IsArmour(hit.collider);
            }
            return steel;
        }
        static void Clang(RaycastHit plate, float power, bool he = false)
        {
            var at = plate.point; float dist = Away(at); Anchor anchor = null; var on = plate.collider.transform;
            if (_rides.Count < 32) { anchor = new Anchor(); _rides.Add(new Ride { On = on, From = on.position, A = anchor, Until = Time.time + 4f }); }
            float floor = Physics.Raycast(at + plate.normal * 1.5f, Vector3.down, out RaycastHit under, 8f, -5, QueryTriggerInteraction.Ignore) ? under.point.y : at.y - 8f;
            if (he) { Core.Smash(N(at), N(plate.normal), power, floor, Time.time, dist, anchor); Light(Profile.All[power > 1.5f ? "explosion_big" : "explosion_medium"], at, plate.normal, dist); if (!_smashTold) { _smashTold = true; Plugin.L.LogInfo("First HE shell on armour (power " + power + "), shown as flash and pale smoke: " + plate.collider.name); } return; }
            Core.Armour(N(at), N(plate.normal), power, floor, Time.time, dist, anchor);
            if (power > 0.7f) Light(Profile.All["explosion_ap"], at, plate.normal, dist);
            if (!_plateTold) { _plateTold = true; Plugin.L.LogInfo("First shell on armour, shown as sparks: " + plate.collider.name); }
        }
        internal static bool Plate(Transform fx, float power, bool he = false)
        {
            if (!Setup() || !OnArmour(fx, out var plate)) return false; Clang(plate, power, he); return true;
        }
        // Did this shell strike a building? True for the side of something solid and wide (not a tree, pole, soldier or vehicle), or for a roof or upper floor.
        // Hits on terrain, roads and anything lying on the ground keep throwing earth.
        static bool _wallTold, _roofTold;
        static bool IsRock(Collider c) { var s = c.name; return s.Contains("rock", StringComparison.OrdinalIgnoreCase) || s.Contains("boulder", StringComparison.OrdinalIgnoreCase) || s.Contains("cliff", StringComparison.OrdinalIgnoreCase); }
        internal static bool Wall(Profile p, Transform fx)
        {
            if (p.Column <= 0 || p.Clods <= 0 || p.Style is Style.Grenade or Style.Fireball or Style.Vehicle || !Setup()) return false;
            OnArmour(fx, out var hit); var c = hit.collider; if (c == null || IsTerrain(c) || IsArmour(c) || IsBody(c) || IsRock(c)) return false;
            var n = hit.normal; var at = hit.point; bool roof = n.y > 0.5f;
            if (roof)
            {
                // Open space underneath means a storey, not the ground.
                if (!Physics.Raycast(at + Vector3.down * 0.6f, Vector3.down, out RaycastHit under, 30f, -5, QueryTriggerInteraction.Ignore) || under.distance < 1.6f) return false;
            }
            else
            {
                var side = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized; var other = Vector3.Cross(n, side); int solid = 0;
                for (int i = 0; i < 4; i++)
                {
                    var o = (i < 2 ? side : other) * ((i & 1) == 0 ? 0.8f : -0.8f);
                    if (Physics.Raycast(at + o + n * 0.6f, -n, out RaycastHit h, 1.1f, -5, QueryTriggerInteraction.Ignore) && Vector3.Dot(h.normal, n) > 0.7f && !IsTerrain(h.collider)) solid++;
                }
                if (solid < 2) return false;
            }
            float dist = Away(at), floor = roof ? at.y : Physics.Raycast(at + n * 1.2f, Vector3.down, out RaycastHit below, 45f, -5, QueryTriggerInteraction.Ignore) ? below.point.y : at.y - 45f;
            if (!roof && at.y - floor < 1f) return false; // at the foot of a wall the ground takes the blast: full earth
            Core.Breach(p, N(at), N(n), floor, Time.time, dist); Light(p, at, n, dist);
            if (roof ? !_roofTold : !_wallTold) { if (roof) _roofTold = true; else _wallTold = true; Plugin.L.LogInfo($"First shell on a {(roof ? "roof or upper floor" : "wall")}, shown as masonry: {c.name}, {at.y - floor:0.0} m up"); }
            return true;
        }
        static bool Put(RaycastHit hit, ref Vector3 at) { at = hit.point; return true; }

        internal static bool Plume(Profile p, Vector3 at)
        {
            if (!Setup()) return false;
            Core.Splash(N(at), Mathf.Max(3f, p.Column * 0.8f) * Plugin.Size.Value, Time.time, Away(at)); return true;
        }

        static int _axis; // which side of the effect faced the surface last time; nearly always the same
        internal static bool Bullet(Strike k, Transform fx, bool wet)
        {
            if (!Setup()) return false;
            var at = fx.position; float dist = Away(at); if (GoreMod.Quiet(at)) return true; // a blow the gore mod keeps clean: draw nothing, hide the original
            if (k.Surface == Surface.Flesh) { if (GoreMod.Active) return false; k = Wound(k.Blood, wet); } var n = Vector3.up; var on = k.Surface;
            if (on == Surface.Water || wet && on != Surface.Flesh) return false; // bullets on water keep the game's own splash (the user's choice)
            if (on == Surface.Flesh) n = _axis == 0 ? fx.up : _axis == 1 ? fx.forward : _axis == 2 ? -fx.forward : Vector3.up; // same orientation as other hits; no need to probe the body
            else
                for (int i = 0; i < 4; i++)
                {
                    int a = (_axis + i) & 3; var axis = a == 0 ? fx.up : a == 1 ? fx.forward : a == 2 ? -fx.forward : Vector3.up;
                    if (!Physics.Raycast(at + axis * 0.25f, -axis, out RaycastHit hit, 0.5f, -5, QueryTriggerInteraction.Ignore)) continue;
                    var m = hit.normal; if (Vector3.Dot(m, axis) <= 0.3f) continue;
                    _axis = a; n = m; at = hit.point;
                    // Some body parts are labelled as an ordinary surface. Metal is left alone: that is a helmet.
                    if (on != Surface.Metal && dist < 120 && IsBody(hit.collider)) { if (GoreMod.Active) return false; k = Wound(true, wet); on = Surface.Flesh; break; }
                    if (on == Surface.Masonry && IsTerrain(hit.collider)) on = Surface.Soil;
                    else if (on == Surface.Masonry && IsArmour(hit.collider)) { if (k.Height > 2f) { Clang(hit, 0.45f); return true; } on = Surface.Metal; } // autocannons use one effect for everything they hit
                    break;
                }
            Core.Hit(k, on, N(at), N(n), _soil, Time.time, dist, Plugin.ImpactSize.Value);
            return true;
        }
        // Whether a soldier bleeds is decided by the game's own gore setting. Other mods swap in the bloodless effect near smoke and water
        // to stop the original blood showing through; ours is sorted against smoke already, so only hits on water stay bloodless.
        static readonly Strike _blood = Strike.All["ImpactFX_flesh"], _dry = Strike.All["ImpactFX_flesh_noBlood"];
        static bool _gore = true, _goreKnown; static float _goreAt = -100; static int _hits, _marked, _restored;
        static Strike Wound(bool marked, bool wet)
        {
            if (Time.unscaledTime - _goreAt > 3f)
            {
                _goreAt = Time.unscaledTime;
                try { var g = SavableData.Settings?.system; if (g != null) _gore = g.goreLevel != GameSettingsSystem.GoreLevel.NoDismembermentAndBlood; _goreKnown = g != null; }
                catch (Exception e) { if (_goreKnown || _hits == 0) Plugin.L.LogWarning("Cannot read the gore setting: " + e.Message); _goreKnown = false; }
            }
            bool bleed = _goreKnown ? _gore && (marked || !wet) : marked;
            _hits++; if (!marked) { _marked++; if (bleed) _restored++; }
            if (_hits == 25 || _hits % 250 == 0) Plugin.L.LogInfo($"Soldier hits: {_hits}, sent as bloodless: {_marked}, blood restored: {_restored}, gore setting allows blood: {(_goreKnown ? _gore.ToString() : "unknown")}");
            return bleed ? _blood : _dry;
        }
        static readonly Dictionary<int, bool> _bodies = new();
        static bool IsBody(Collider c)
        {
            if (c == null) return false; int id = c.GetInstanceID(); if (_bodies.TryGetValue(id, out bool t)) return t;
            if (_bodies.Count > 4000) _bodies.Clear(); return _bodies[id] = c.GetComponent<BodyPart>() != null;
        }
        static readonly Dictionary<int, bool> _terrain = new();
        static bool IsTerrain(Collider c)
        {
            if (c == null) return false; int id = c.GetInstanceID(); if (_terrain.TryGetValue(id, out bool t)) return t;
            if (_terrain.Count > 4000) _terrain.Clear(); return _terrain[id] = c.GetIl2CppType().Name == "TerrainCollider" || c.name.StartsWith("Terrain", StringComparison.OrdinalIgnoreCase); // some maps use a plain mesh for the ground
        }

        // ------------------------------------------------------------------ the game's smoke clouds

        sealed class Cloud { public int Id; public GameObject Go; public ParticleSystemRenderer[] Parts; public ParticleSystemRenderer Main; public float Until, Check; }
        static readonly List<Cloud> _clouds = new(); static readonly List<float> _far = new();
        internal static void TrackSmoke(GameObject go)
        {
            int id = go.GetInstanceID(); foreach (var c in _clouds) if (c.Id == id) { c.Until = Time.time + 180; return; }
            if (_clouds.Count < 40) _clouds.Add(new Cloud { Id = id, Go = go, Parts = go.GetComponentsInChildren<ParticleSystemRenderer>(true).ToArray(), Until = Time.time + 180 });
        }
        static void Clouds(Vector3 eye)
        {
            _far.Clear();
            for (int i = _clouds.Count - 1; i >= 0; i--)
            {
                var c = _clouds[i]; if (c.Go == null || Time.time > c.Until || !c.Go.activeInHierarchy) { _clouds.RemoveAt(i); continue; }
                if (Time.time > c.Check)
                {
                    c.Check = Time.time + 0.5f; c.Main = null; float best = 0; // the cloud proper is its biggest part
                    foreach (var r in c.Parts) if (r != null && r.enabled) { float s = r.bounds.extents.sqrMagnitude; if (s > best) { best = s; c.Main = r; } }
                }
                if (c.Main != null) _far.Add(Vector3.Distance(eye, c.Main.bounds.center));
            }
            if (_far.Count > 1) _far.Sort();
        }

        // ------------------------------------------------------------------ drawing

        // One mesh per layer and softness. Each grows and shrinks with the action, and is switched off when empty.
        sealed class Slot
        {
            public Transform T; public MeshFilter Filter; public MeshRenderer Renderer; public bool On; public int Room, Used, Next; public float Calm; public Vector3 At;
            Mesh _mesh; Il2CppStructArray<Vector3> _pos; Il2CppStructArray<Vector2> _uv; Il2CppStructArray<Color> _col;
            public Slot(Transform root, Material m)
            {
                var g = new GameObject("layer") { hideFlags = HideFlags.HideAndDontSave }; g.transform.SetParent(root, false); T = g.transform; Filter = g.AddComponent<MeshFilter>(); Renderer = g.AddComponent<MeshRenderer>();
                Renderer.sharedMaterial = m; Renderer.shadowCastingMode = ShadowCastingMode.Off; Renderer.receiveShadows = false; Renderer.lightProbeUsage = LightProbeUsage.Off; Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off; Renderer.enabled = false;
            }
            public void Fit(int quads)
            {
                int fit = 64; while (fit < quads) fit *= 2; float now = Time.unscaledTime; if (fit * 2 >= Room) Calm = now;
                if (fit <= Room && !(fit * 4 <= Room && now - Calm > 10f)) return;
                if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
                Room = fit; Used = 0; _pos = new Il2CppStructArray<Vector3>(fit * 4); _uv = new Il2CppStructArray<Vector2>(fit * 4); _col = new Il2CppStructArray<Color>(fit * 4); var tri = new int[fit * 6];
                for (int i = 0; i < fit; i++) { int o = i * 6, v = i * 4; tri[o] = v; tri[o + 1] = v + 1; tri[o + 2] = v + 2; tri[o + 3] = v; tri[o + 4] = v + 2; tri[o + 5] = v + 3; }
                _mesh = new Mesh { name = "BlastFX", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 }; _mesh.MarkDynamic();
                _mesh.vertices = _pos; _mesh.uv = _uv; _mesh.colors = _col; _mesh.triangles = (Il2CppStructArray<int>)tri; _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 20000f); Filter.sharedMesh = _mesh;
            }
            public unsafe void Write(Vertex[] v, int start, int count, bool soft)
            {
                // Il2Cpp arrays keep their elements right after a four-pointer header.
                int head = 4 * IntPtr.Size, o = Next * 4, n = count * 4; float ox = At.x, oy = At.y, oz = At.z; Next += count;
                var p = (Vector3*)((byte*)_pos.Pointer + head) + o; var u = (Vector2*)((byte*)_uv.Pointer + head) + o; var c = (Color*)((byte*)_col.Pointer + head) + o;
                fixed (Vertex* src = &v[start * 4])
                    for (int i = 0; i < n; i++)
                    {
                        var s = src + i; p[i] = new Vector3(s->P.X - ox, s->P.Y - oy, s->P.Z - oz); u[i] = new Vector2(s->UV.X, s->UV.Y);
                        // The soft shader multiplies by opacity twice, so hand it the square root.
                        if (soft) { float a = MathF.Sqrt(s->C.W); c[i] = new Color(s->C.X * a, s->C.Y * a, s->C.Z * a, a); } else c[i] = new Color(s->C.X, s->C.Y, s->C.Z, s->C.W);
                    }
            }
            public unsafe void Finish()
            {
                int n = Next * 4; if (Used > n) { var p = (Vector3*)((byte*)_pos.Pointer + 4 * IntPtr.Size); for (int i = n; i < Used; i++) p[i] = default; }
                Used = n; _mesh.vertices = _pos; _mesh.uv = _uv; _mesh.colors = _col; T.position = At;
            }
            public void Show(bool on) { if (On != on) { On = on; Renderer.enabled = on; } }
        }
        static readonly Slot[] _slots = new Slot[Layers.MaxLayers * Layers.Classes]; static readonly Layers _layers = new(); static int[] _where = new int[1024]; static bool _any;
        static readonly Stopwatch _clock = new(); static float _cost; static int _lightTick; static Num.Vector3 _day = new(0.8f);

        public void LateUpdate()
        {
            if (_broken) return;
            try { var cam = Cam(); if (cam == null) return; if (!_ready) Setup(); if (!_ready || _root == null) return; LookForSoftShader(cam); Test(cam); Draw(cam); } catch (Exception e) { Fail("update", e); }
        }

        static void Draw(Camera cam)
        {
            for (int i = 0; i < _lights.Length; i++)
            {
                var l = _lights[i]; if (l == null || !l.enabled) continue; float a = (Time.time - _lit[i]) / 0.25f;
                if (a >= 1 || a < 0) l.enabled = false; else l.intensity = _peak[i] * (1 - a) * (1 - a);
            }
            if (Core.ParticleCount == 0) { if (_any) { foreach (var s in _slots) s?.Show(false); _any = false; } return; }
            Carry(); _clock.Restart(); var t = cam.transform; var eye = t.position; var fwd = t.forward;
            if (_lightTick-- <= 0) { _lightTick = 12; _day = Daylight(); }
            Core.ViewY = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad); Core.ViewX = Core.ViewY * cam.aspect;
            Core.Build(N(eye), N(t.right), N(t.up), N(fwd), Time.time, _day, Fog());

            Clouds(eye); _layers.Cut(_far); int groups = Core.GroupCount; if (_where.Length < groups) _where = new int[groups * 2];
            for (int i = 0; i < groups; i++) _where[i] = _layers.Slot(Core.Groups[i]);
            for (int i = 0; i < _slots.Length; i++)
            {
                int q = _layers.Quads[i]; if (q == 0) { _slots[i]?.Show(false); continue; }
                var s = _slots[i] ??= new Slot(_root.transform, _mats[i % Layers.Classes]); s.Fit(q); s.Next = 0; s.At = eye + fwd * _layers.SortDistance(i);
            }
            for (int i = 0; i < groups; i++) { ref var g = ref Core.Groups[i]; _slots[_where[i]].Write(Core.Vertices, g.Start, g.Count, _soft); }
            for (int i = 0; i < _slots.Length; i++) if (_layers.Quads[i] > 0) { _slots[i].Finish(); _slots[i].Show(true); }
            _any = true;

            // Keep within the time allowance: simplify the geometry when frames run long, restore it when they do not.
            _cost += ((float)_clock.Elapsed.TotalMilliseconds - _cost) * 0.05f; float limit = Plugin.TimeBudget.Value;
            if (_cost > limit) Core.Budget = Math.Max(1500, (int)(Core.Budget * 0.97f)); else if (_cost < limit * 0.7f && Core.Budget < BlastCore.MaxQuads) Core.Budget = Math.Min(BlastCore.MaxQuads, Core.Budget + 60);
            if (Plugin.ShowStats.Value && Time.unscaledTime > _nextStat) { _nextStat = Time.unscaledTime + 5; Plugin.L.LogInfo($"{_cost:0.00} ms, {Core.ParticleCount} particles, {Core.QuadCount} quads, {_layers.Quads.Count(q => q > 0)} draws, {_far.Count} smoke clouds, smoke cover {Core.Coverage:0.0}"); }
        }
        static float _nextStat;

        // ------------------------------------------------------------------ scene

        static Camera Cam() { var c = Camera.main; if (c != null) return c; return Camera.allCamerasCount > 0 ? Camera.allCameras[0] : null; }
        static Num.Vector3 N(Vector3 v) => new(v.x, v.y, v.z);

        // Finding the sun must never be able to stop the effects: look rarely, accept none, fall back to plain daylight.
        static Light _sun; static float _nextSun = -1, _nextSearch; static bool _lightWarned;
        static Light Sun()
        {
            if (Time.unscaledTime < _nextSun) return _sun != null ? _sun : null;
            _nextSun = Time.unscaledTime + 5f; Light set = null;
            try { set = RenderSettings.sun; } catch { }
            if (set != null) { _sun = set; return _sun; }
            // Searching every light is slow, so one found that way is kept for half a minute while it still shines.
            bool good = _sun != null && _sun.isActiveAndEnabled; if (good && Time.unscaledTime < _nextSearch) return _sun; _sun = null; _nextSearch = Time.unscaledTime + 30f;
            if (_sun == null)
                try { foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) if (l != null && l.type == LightType.Directional && l.isActiveAndEnabled && (_sun == null || l.intensity > _sun.intensity)) _sun = l; } catch { }
            if (_sun == null) _nextSun = Time.unscaledTime + 20f;
            return _sun;
        }
        static Num.Vector3 Daylight()
        {
            try { return ReadDaylight(); }
            catch (Exception e) { if (!_lightWarned) { _lightWarned = true; Plugin.L.LogWarning("Could not read the scene light, using plain daylight: " + e.Message); } return new Num.Vector3(0.8f) * Plugin.SmokeBrightness.Value; }
        }
        static Num.Vector3 ReadDaylight()
        {
            var amb = RenderSettings.ambientLight.linear; var c = new Num.Vector3(amb.r, amb.g, amb.b) * 0.5f;
            var sun = Sun(); Core.Relief = 0.25f;
            if (sun != null && sun.isActiveAndEnabled) { var s = sun.color.linear; float k = Mathf.Min(1.2f, sun.intensity) * 0.75f * Mathf.Clamp01(0.15f - sun.transform.forward.y * 3f); c += new Num.Vector3(s.r, s.g, s.b) * k; Core.Sun = N(-sun.transform.forward); Core.Relief = 0.25f + 0.3f * Mathf.Clamp01(k); }
            return Num.Vector3.Clamp(c, new Num.Vector3(0.035f), new Num.Vector3(1.1f)) * Plugin.SmokeBrightness.Value;
        }
        // The game adds its own touches to the engine's fog: thinner higher up, and a limit to how far one can see. Its shaders take both from one global value:
        // x = height the fog thins from, y = how fast, z = the limit in metres (1 or less: none).
        static int _heightFog; static bool _noHeightFog, _limitTold;
        static void GameFog()
        {
            if (!_noHeightFog)
                try { if (_heightFog == 0) _heightFog = Shader.PropertyToID("_CorvoHeightFogParams"); var v = Shader.GetGlobalVector(_heightFog); Core.FogBase = v.x; Core.FogFall = v.y; Core.FogLimit = v.z; return; }
                catch (Exception e) { _noHeightFog = true; Plugin.L.LogWarning("Cannot read the game's height fog, using its vision limit only: " + e.Message); }
            Core.FogFall = 0; try { Core.FogLimit = Corvostudio.SuperDayNightCycle.DayNightCycle.FogVisionLimit; } catch { Core.FogLimit = 0; }
        }
        static bool _fogTold;
        static float Fog()
        {
            if (!RenderSettings.fog) return 0; var mode = RenderSettings.fogMode; float density = RenderSettings.fogDensity;
            Core.Fog = mode == FogMode.Linear ? Haze.Linear : mode == FogMode.ExponentialSquared ? Haze.Squared : Haze.Exponential;
            if (mode == FogMode.Linear) { Core.FogStart = RenderSettings.fogStartDistance; Core.FogEnd = RenderSettings.fogEndDistance; density = 1; }
            GameFog(); if (!_limitTold && Core.FogLimit > 1) { _limitTold = true; Plugin.L.LogInfo($"Fog vision limit: {Core.FogLimit:0} m"); }
            if (!_fogTold) { _fogTold = true; Plugin.L.LogInfo($"Height fog: from {Core.FogBase:0.0} m, fall {Core.FogFall:0.0000}, vision limit {Core.FogLimit:0} m"); Plugin.L.LogInfo(mode == FogMode.Linear ? $"Scene fog: linear, {Core.FogStart:0} to {Core.FogEnd:0} m" : $"Scene fog: {mode}, density {density:0.0000}"); }
            return density;
        }

        // ------------------------------------------------------------------ test key

        static bool _noInput;
        static void Test(Camera cam)
        {
            if (_noInput || Plugin.TestKey.Value == KeyCode.None) return;
            bool down; try { down = Input.GetKeyDown(Plugin.TestKey.Value); } catch { _noInput = true; Plugin.L.LogWarning("Test key is unavailable with this game's input system."); return; }
            if (!down) return;
            Plugin.Cfg.Reload(); Settings(); var f = cam.transform.forward;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            {
                for (int i = 0; i < 8; i++)
                {
                    var d = (f + cam.transform.right * UnityEngine.Random.Range(-0.12f, 0.12f) + cam.transform.up * UnityEngine.Random.Range(-0.05f, 0.05f)).normalized;
                    if (!Physics.Raycast(cam.transform.position + d * 2f, d, out RaycastHit b, 200f, -5, QueryTriggerInteraction.Ignore)) continue;
                    Core.Hit(Strike.All["ImpactFX"], IsTerrain(b.collider) ? Surface.Soil : Surface.Masonry, N(b.point), N(b.normal), _soil, Time.time + i * 0.08f, b.distance, Plugin.ImpactSize.Value);
                    if (i % 4 == 0) Core.Hit(Strike.All["ImpactFX_flesh"], Surface.Flesh, N(b.point + Vector3.up * 1.3f), N(b.normal), _soil, Time.time + i * 0.08f, b.distance, Plugin.ImpactSize.Value);
                }
                return;
            }
            f.y = 0; f.Normalize(); var at = cam.transform.position + f * 30f;
            if (Physics.Raycast(at + Vector3.up * 40f, Vector3.down, out RaycastHit hit, 120f, -5, QueryTriggerInteraction.Ignore)) at = hit.point;
            var e = Profile.All.ElementAt(_test++ % Profile.All.Count); Plugin.L.LogInfo($"Test blast: {e.Key}"); if (e.Value.Style == Style.Vehicle) at += Vector3.up * 1.6f; Blast(e.Value, at);
        }
    }
}
