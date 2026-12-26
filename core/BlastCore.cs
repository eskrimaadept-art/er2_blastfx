using System;
using System.Collections.Generic;
using System.Numerics;

namespace BlastFX
{
    public enum Style { Mortar, Artillery, Grenade, HighExplosive, Fireball, Vehicle }

    public sealed class Profile
    {
        // Column = height in metres of the thrown-earth column; Fire = size of a lasting fireball (0 = flash only).
        public float Radius = 5, Column = 10, Fire = 0, Smoke = 1, Soot = 0.3f, Flash = 1;
        public float Bubble = 0; // across, in metres, of the game's own heat-shimmer shockwave in this effect (0 = none); our dust keeps clear of its edge while it lasts
        public float Snap = 0; // hard flash, white-hot streaks and thrown chunks of a fast, flat-shooting HE shell
        public int Trails = 6, Sparks = 10, Clods = 60, Frags = 0; // Frags = glowing shrapnel
        public Style Style = Style.Mortar;

        // Keys are the game's own effect prefab names.
        public static readonly Dictionary<string, Profile> All = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase)
        {
            ["explosion_grenade"]     = new Profile { Bubble = 15, Radius = 1.8f, Column = 5f,   Smoke = 0.8f, Trails = 3, Sparks = 10, Clods = 46, Frags = 340, Style = Style.Grenade },
            ["explosion_small"]       = new Profile { Bubble = 15, Radius = 2.2f, Column = 6.5f, Smoke = 0.8f, Trails = 4, Sparks = 10, Clods = 45 },
            ["explosion_mortar"]      = new Profile { Snap = 0.45f, Bubble = 20, Radius = 3.2f, Column = 13f,  Smoke = 1.0f, Trails = 5, Sparks = 8,  Clods = 80 },
            ["explosion_medium"]      = new Profile { Bubble = 25, Style = Style.HighExplosive, Radius = 2.7f, Column = 7.5f, Smoke = 1.0f, Soot = 0.5f, Trails = 6, Sparks = 14, Clods = 70, Frags = 150, Snap = 1.5f },
            ["explosion_big"]         = new Profile { Bubble = 25, Style = Style.Artillery, Radius = 6.0f, Column = 23f,  Smoke = 1.1f, Soot = 0.45f, Trails = 8, Sparks = 18, Clods = 130, Snap = 0.6f },
            ["explosion_huge"]        = new Profile { Bubble = 40, Style = Style.Artillery, Radius = 9.5f, Column = 36f,  Smoke = 1.2f, Soot = 0.5f, Trails = 10, Sparks = 22, Clods = 160, Snap = 0.5f },
            ["explosion_ap"]          = new Profile { Radius = 1.2f, Column = 2.6f, Smoke = 0.5f, Soot = 0.1f, Trails = 2, Sparks = 22, Clods = 18 },
            ["explosion_flak"]        = new Profile { Bubble = 15, Radius = 3.5f, Column = 0,    Smoke = 1.2f, Soot = 0.95f, Fire = 0.35f, Trails = 5, Sparks = 12, Clods = 0 },
            ["Explosion_vehicle_big"] = new Profile { Bubble = 12, Style = Style.Vehicle, Flash = 0.4f, Radius = 2.7f, Column = 0, Fire = 0.9f, Smoke = 1.2f, Trails = 0, Sparks = 0, Clods = 0 },
            // Not game names: the plugin picks these from the part that blew up.
            ["vehicle_engine"]        = new Profile { Bubble = 12, Style = Style.Vehicle, Flash = 0.4f, Radius = 2.0f, Column = 0, Fire = 0.45f, Smoke = 0.8f, Trails = 0, Sparks = 0, Clods = 0 },
            ["vehicle_fuel"]          = new Profile { Bubble = 12, Style = Style.Vehicle, Flash = 0.4f, Radius = 3.0f, Column = 0, Fire = 1f, Smoke = 1.4f, Trails = 0, Sparks = 0, Clods = 0 },
            // Not a game name: the plugin uses this one when a plane blows up.
            ["plane_crash"]           = new Profile { Bubble = 25, Style = Style.Fireball, Radius = 7.5f, Column = 11f, Smoke = 1.3f, Soot = 0.9f, Trails = 9, Sparks = 40, Clods = 45 },
        };
    }

    public enum Surface { Soil, Masonry, Wood, Metal, Water, Flesh }

    public sealed class Strike
    {
        public float Height; public Surface Surface; public bool Blood;
        // The game shares one effect between earth and masonry; the caller refines that from what was hit.
        public static readonly Dictionary<string, Strike> All = new Dictionary<string, Strike>(StringComparer.OrdinalIgnoreCase)
        {
            ["ImpactFX"]            = new Strike { Height = 1.5f, Surface = Surface.Masonry },
            ["ImpactFX_wood"]       = new Strike { Height = 0.8f, Surface = Surface.Wood },
            ["ImpactFX_metal"]      = new Strike { Height = 0.6f, Surface = Surface.Metal },
            ["impactFX_autocannon"] = new Strike { Height = 3.4f, Surface = Surface.Masonry },
            ["impactFX_water"]      = new Strike { Height = 1.4f, Surface = Surface.Water },
            // The game picks the bloodless one itself when its gore setting says so.
            ["ImpactFX_flesh"]         = new Strike { Height = 1f, Surface = Surface.Flesh, Blood = true },
            ["ImpactFX_flesh_noBlood"] = new Strike { Height = 1f, Surface = Surface.Flesh },
        };
    }

    public enum Haze : byte { Exponential, Squared, Linear }

    public struct Vertex { public Vector3 P; public Vector2 UV; public Vector4 C; }

    // Engine-independent particle simulation. Produces one depth-sorted quad list.
    public sealed class BlastCore
    {
        public const int MaxQuads = 16384;
        enum Sheet : byte { Fire, Smoke, Mortar, Artillery, Jet0, Jet1, Jet2, Water, Fire1, Mortar1, Mortar2, Artillery1, Artillery2, Grenade0, Grenade1, Grenade2, Blaze, Burst, Plume0, Plume1, Glow, Streak, Clod, Splat, Ring, Spark } // Blaze and Burst are the game's own flames
        static bool Big(Sheet s) => s <= Sheet.Artillery || (s > Sheet.Water && s < Sheet.Glow);
        // Shape picks: 0..2 of a family, never the same one twice running.
        int _lastM = -1, _lastA = -1, _lastG = -1, _lastH = -1;
        int Pick(ref int last) { int k = last < 0 ? _r.Next(3) : (last + 1 + _r.Next(2)) % 3; return last = k; }
        static Sheet Of(Sheet first, Sheet more, int k) => k == 0 ? first : (Sheet)((int)more + k - 1);
        enum Shape : byte { Billboard, Upright, Spark, Trail, Jet, Flat }

        struct Particle
        {
            public Sheet Sheet; public Shape Shape; public bool Flip, Lit;
            public float Birth, Life, Size0, Size1, SizePow, Rot, Spin, Alpha, FadeIn, FadeOut, Gain, Gravity, Drag, Frame0, Frame1, FramePow, Wind, Bias, Floor, Aspect, Rank; public bool Hug; public float Topple; public Land Land; public Vector3 Origin, Heart, Gap, Face; public float HeartR, GapR, GapUntil; public Anchor Anchor;
            public Vector3 Pos, Vel, Tint, Tint1, Dir; public bool Fades; // Fades: colour drifts from Tint to Tint1 as dust thins
        }
        struct Key { public float Depth; public int Start, Count; public Soft Soft; }

        public Vector3 Wind = new Vector3(0.7f, 0, 0.35f);
        public float SizeMul = 1, Density = 1, SmokeLife = 1, FireGain = 1.7f, Arcs = 0, Blood = 1;
        public int MaxBlasts = 24;
        public Vector3 Sun = Vector3.Normalize(new Vector3(0.5f, 0.7f, -0.3f)); public float Relief = 0.5f; // direction towards the sun; strength of its shading on smoke
        Vector3 _nx, _ny, _nz; bool _round, _shade;
        public readonly Vertex[] Vertices = new Vertex[MaxQuads * 4];
        public int QuadCount { get; private set; }
        public readonly Group[] Groups = new Group[MaxQuads]; public int GroupCount { get; private set; }
        // Tangents of the half field of view; anything wholly outside is skipped.
        public float ViewX = 1e6f, ViewY = 1e6f;
        // Screens' worth of overlapping smoke allowed before the thinnest is faded out.
        public float SmokeBudget = 9f; float _keep = 1; public float Coverage { get; private set; }
        public int Budget = MaxQuads; // lowered by the host when frames run long
        readonly Vertex[] _grid = new Vertex[V * V];
        public int ParticleCount => _ps.Count;

        readonly List<Particle> _ps = new List<Particle>(2048);
        readonly Queue<float> _recent = new Queue<float>(), _hits = new Queue<float>();
        readonly Vertex[] _raw = new Vertex[MaxQuads * 4];
        readonly Key[] _keys = new Key[MaxQuads]; int _k;

        // Motion between animation frames, baked by the simulator: (9x9 vertices) x (xy to next frame, xy from previous).
        const int G = 8, V = G + 1; static readonly int[] First = { 0, 64, 128, 192, 256, 288, 320, 352, 376, 440, 504, 568, 632, 696, 760, 824, 888, 937, 1018, 1050 }, Frames = { 64, 64, 64, 64, 32, 32, 32, 24, 64, 64, 64, 64, 64, 64, 64, 64, 49, 81, 32, 32 };
        static float[] _flow; static ulong[] _mask; // _mask: which of the 8x8 parts of each frame hold any picture
        public static bool Trim = true, Lean = true; static ulong[] _wide; // _wide: the same grown by one part all round, for bent pictures
        public static float HalfTurn = 0.5f, MaxLag = 0.52f; // jets: share of the viewer's walk round them that the card follows (1 = always faces the viewer), and the most it may lag (radians)
        public bool SoftEdges = true; public bool Smoothing = true; // off only for comparison tests
        public static void LoadFlow(System.IO.Stream packed)
        {
            using var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionMode.Decompress); using var ms = new System.IO.MemoryStream(); z.CopyTo(ms); var b = ms.ToArray();
            int n = 888 * V * V * 4; if (b.Length != n * 2 + 888 * 8) throw new InvalidOperationException("motion data has the wrong size: " + b.Length);
            var f = new float[n]; for (int i = 0; i < n; i++) f[i] = BitConverter.ToInt16(b, i * 2) / 32767f * 0.12f;
            var m = new ulong[888]; for (int i = 0; i < 888; i++) m[i] = BitConverter.ToUInt64(b, n * 2 + i * 8); _mask = m;
            var g = new ulong[888]; for (int i = 0; i < 888; i++) { ulong x = m[i]; x |= (x & ~0x8080808080808080UL) << 1 | (x & ~0x0101010101010101UL) >> 1; g[i] = x | x << 8 | x >> 8; } _wide = g; _flow = f;
        }
        // Switches the burning recipes over to the game's own flame pictures, which sit in an extra row at the bottom of the atlas.
        // art[0] and art[1] are the game's flames and may be null (Game Flames off or unreadable): those places stay empty and the mod's own flames are used.
        public static bool HasArt { get; private set; } public static bool HasPlume { get; private set; } static float _tall = 1;
        public static void UseArt(byte[][] art, byte[] plume = null)
        {
            const int all = 888 + 49 + 81 + 64; var f = new float[all * V * V * 4]; Array.Copy(_flow, f, 888 * V * V * 4); var m = new ulong[all]; Array.Copy(_mask, m, 888); var g = new ulong[all]; Array.Copy(_wide, g, 888); int at = 888;
            for (int a = 0; a < 2; a++) if (art[a] == null) at += GameArt.Across[a] * GameArt.Across[a]; else foreach (var x in GameArt.Occupied(art[a], GameArt.Across[a])) m[at] = g[at++] = x;
            if (plume != null)
            {
                int n = 64 * V * V * 4; for (int i = 0; i < n; i++) f[at * V * V * 4 + i] = BitConverter.ToInt16(plume, i * 2) / 32767f * 0.12f;
                for (int i = 0; i < 64; i++) { ulong x = BitConverter.ToUInt64(plume, n * 2 + i * 8); m[at + i] = x; x |= (x & ~0x8080808080808080UL) << 1 | (x & ~0x0101010101010101UL) >> 1; g[at + i] = x | x << 8 | x >> 8; }
                HasPlume = true;
            }
            _mask = m; _wide = g; _flow = f; _tall = 8192f / 10240f; HasArt = art[0] != null && art[1] != null;
        }
        Random _r = new Random(1);
        int _n;

        float Rnd(float a, float b) => a + (b - a) * (float)_r.NextDouble();
        public void Clear() { _ps.Clear(); _recent.Clear(); _hits.Clear(); }
        public void Seed(int s) => _r = new Random(s);

        public static bool Oomph = true; float _near = 50;
        public bool Spawn(Profile p, Vector3 pos, bool grounded, Vector3 soil, float now, float distance, Land land = null, Anchor anchor = null)
        {
            _near = distance;
            int before = _ps.Count; Recipe(p, pos, grounded, soil, now, distance);
            if (p.Bubble > 0) Clearing(before, pos + Vector3.UnitY * p.Radius * SizeMul * 0.3f, p.Radius * SizeMul, p.Bubble * 0.5f, now);
            if (anchor != null) for (int i = before; i < _ps.Count; i++) { var q = _ps[i]; q.Anchor = anchor; _ps[i] = q; }
            // Big dirt blasts are shaded as one body: the side towards the sun is brighter.
            if (grounded && p.Column > 0 && p.Style < Style.HighExplosive) { float h = p.Column * SizeMul; for (int i = before; i < _ps.Count; i++) { var q = _ps[i]; if (!q.Lit) continue; q.Heart = pos + Vector3.UnitY * h * 0.35f; q.HeartR = h * 0.45f; _ps[i] = q; } }
            if (land != null && !land.Flat) for (int i = before; i < _ps.Count; i++)
            {
                var q = _ps[i]; if (q.Shape != Shape.Upright && !q.Hug && q.Gravity <= 0) continue;
                if (q.Shape == Shape.Jet && land.At(q.Pos.X - pos.X, q.Pos.Z - pos.Z) < -0.5f * land.Radius) q.Life = 0; // nothing to hit over a drop
                q.Land = land; q.Origin = pos; if (q.Gravity > 0 && q.Floor > float.MinValue) q.Floor += land.Lowest; _ps[i] = q;
            }
            return true;
        }

        bool Recipe(Profile p, Vector3 pos, bool grounded, Vector3 soil, float now, float distance)
        {
            while (_recent.Count > 0 && now - _recent.Peek() > 6f) _recent.Dequeue();
            // Under a barrage keep the main shapes but thin out the small stuff.
            float load = Math.Clamp(1.5f - _recent.Count / (float)Math.Max(1, MaxBlasts), 0.3f, 1f);
            _recent.Enqueue(now);
            float detail = load * Density * (distance > 220 ? 0.35f : distance > 110 ? 0.65f : 1f);
            float R = p.Radius * SizeMul, slow = MathF.Sqrt(MathF.Max(0.3f, R / 5f));
            var up = Vector3.UnitY; float floor = grounded ? pos.Y : float.MinValue; float fire = Rnd(0.75f, 1.3f);
            int Count(float n) => n <= 0 ? 0 : Math.Max(1, (int)MathF.Round(n * detail));

            float H = grounded ? p.Column * SizeMul * Rnd(0.86f, 1.15f) : 0, tempo = MathF.Sqrt(MathF.Max(0.25f, MathF.Max(H, 4f) / 13f)) * Rnd(0.92f, 1.12f);
            var dark = soil * (0.62f - 0.30f * p.Soot) * Rnd(0.80f, 1.22f); var pale = Vector3.Lerp(soil * 1.5f, new Vector3(0.50f, 0.47f, 0.43f), 0.55f);

            // Flash: a couple of frames, small and hot
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.07f + 0.012f * R, Size0 = R * 0.5f, Size1 = R * 1.1f, SizePow = 0.5f, Alpha = 0.9f * p.Flash, FadeOut = 1f, Gain = 4.5f, Tint = new Vector3(1f, 0.80f, 0.52f), Pos = pos + up * R * 0.25f, Bias = R * 0.8f, FramePow = 1 }, now);
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.22f + 0.02f * R, Size0 = R * 1.1f, Size1 = R * 1.8f, SizePow = 0.5f, Alpha = 0.22f + 0.15f * MathF.Min(1, p.Fire), FadeOut = 1f, Gain = 2f, Tint = new Vector3(1f, 0.45f, 0.14f), Pos = pos + up * R * 0.3f, Bias = R * 0.8f, FramePow = 1 }, now);
            // The brief fire at the foot of the column
            if (p.Style != Style.Artillery || H <= 0) Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = 0.42f * slow, Size0 = R * 0.45f * fire, Size1 = R * 0.75f * fire, SizePow = 0.3f, Alpha = 1, FadeIn = 0.005f, FadeOut = 0.85f, Gain = FireGain, Tint = Vector3.One, Lit = true, Pos = pos + up * R * 0.25f, Frame0 = 4, Frame1 = 34, FramePow = 0.7f, Bias = -R * 0.2f, Floor = floor }, now);

            // Lasting fireball: burning vehicles and air bursts only
            int fires = p.Style >= Style.Fireball ? 0 : p.Fire >= 1f ? _r.Next(2, 5) : p.Fire > 0 ? 1 : 0;
            for (int i = 0; i < fires; i++)
            {
                float s = R * (1.0f + 0.9f * p.Fire) * (i == 0 ? Rnd(0.88f, 1.12f) : Rnd(0.5f, 0.9f));
                Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(2.0f, 2.6f) * slow, Size0 = s * 0.8f, Size1 = s * 1.35f, SizePow = 0.35f, Alpha = 1, FadeIn = 0.005f, FadeOut = 0.35f, Gain = FireGain, Tint = Vector3.One, Lit = true, Flip = _r.Next(2) == 0,
                    Rot = Rnd(-0.25f, 0.25f), Pos = pos + new Vector3(Rnd(-0.28f, 0.28f) * (i == 0 ? 0 : 1), Rnd(0.22f, 0.5f), Rnd(-0.28f, 0.28f) * (i == 0 ? 0 : 1)) * R, Vel = up * Rnd(1.2f, 2.4f) * slow, Drag = 1.1f, Wind = 0.6f, Frame1 = 63, FramePow = 0.72f, Bias = R * 0.18f, Floor = floor }, now);
            }
            if (fires > 0 || (H <= 0 && p.Style < Style.HighExplosive))
            {
                // Dark billows around a fireball, an air burst, or a hit with no earth to throw
                int smokes = Math.Max(2, (int)MathF.Round(5 * p.Smoke * MathF.Min(1, detail + 0.3f))); float shade = 0.46f - 0.36f * p.Soot;
                for (int i = 0; i < smokes; i++)
                {
                    float s = R * Rnd(0.7f, 1.1f), k = Rnd(0.85f, 1.15f) * shade; var t0 = new Vector3(k, k * 0.95f, k * 0.89f);
                    Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(4.5f, 8f) * slow * SmokeLife, Size0 = s * 0.6f, Size1 = s * 2.4f, SizePow = 0.5f, Alpha = 0.85f, FadeIn = 0.05f, FadeOut = 0.75f, Gain = 1, Tint = t0, Tint1 = Vector3.Lerp(t0, new Vector3(0.4f), 0.35f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                        Rot = Rnd(-0.5f, 0.5f), Spin = Rnd(-0.06f, 0.06f), Pos = pos + new Vector3(Rnd(-0.4f, 0.4f), Rnd(0.35f, 0.95f), Rnd(-0.4f, 0.4f)) * R, Vel = new Vector3(Rnd(-1.2f, 1.2f), Rnd(1.6f, 4.2f), Rnd(-1.2f, 1.2f)) * slow, Drag = 0.75f, Wind = 1, Frame1 = 54, FramePow = 0.55f, Floor = floor }, now + Rnd(0.02f, 0.22f) * slow);
                }
            }

            if (p.Frags > 0) Shrapnel(p, pos, H, R, detail * (distance > 60 ? 0.5f : 1), pale, floor, now);
            if (p.Snap > 0 && (H > 0 || p.Style == Style.HighExplosive)) Crack(p, pos, H, R, slow, detail, floor, now);
            if (p.Style == Style.HighExplosive) Punch(p, pos, H, R, detail, soil, pale, floor, now);
            else if (p.Style == Style.Fireball) Petrol(p, pos, H, R, slow, detail, pale, floor, now);
            else if (p.Style == Style.Vehicle) Burn(p, pos, R, detail, now);
            else if (H > 0 && p.Style == Style.Grenade) Grenade(p, pos, H, R, tempo, detail, soil, pale, floor, now);
            else if (H > 0 && p.Style == Style.Artillery) Shell(p, pos, H, R, tempo, slow, detail, dark, pale, floor, now);
            else if (H > 0)
            {
                // The earth column: simulated head plus streaking grains. Plays on the clock it was baked with.
                // Every shell has its own dirt: sooty, brown or pale.
                int mix = _r.Next(20); var ash = new Vector3(0.060f, 0.056f, 0.053f); if (mix < 7) { dark = Vector3.Lerp(dark, ash, 0.62f); pale = Vector3.Lerp(pale, new Vector3(0.30f, 0.295f, 0.29f), 0.6f); } else if (mix > 14) { dark = Vector3.Lerp(dark, pale, 0.38f); pale *= 1.12f; }
                int cols = H > 10 ? 2 : 1, kind = Pick(ref _lastM); float wide = Rnd(0.88f, 1.16f), lean = Rnd(-0.10f, 0.10f);
                Add(new Particle { Sheet = Of(Sheet.Mortar, Sheet.Mortar1, kind), Shape = Shape.Upright, Aspect = 1 / wide, Rot = lean, Life = 3.0f * tempo, Size0 = H * wide * (HasPlume && H > 8 ? 0.38f : 0.50f), Size1 = H * wide * (HasPlume && H > 8 ? 0.46f : 0.58f), SizePow = 0.8f, Alpha = 1, FadeOut = 0.72f, Gain = 1, Tint = dark, Tint1 = Vector3.Lerp(dark, pale, 0.75f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                    Pos = pos - up * 0.02f * H, Wind = 0.4f, Frame1 = 63, FramePow = 0.6667f, Floor = floor }, now);
                // Around it, separate jets thrown in real directions: they slide past each other as the viewer moves.
                int jets = cols == 1 ? 3 : Math.Max(3, (int)MathF.Round(6 * MathF.Min(1, detail + 0.3f))); float turn = Rnd(0, 6.2832f);
                for (int i = 0; i < jets; i++)
                {
                    float a = turn + (i + Rnd(-0.3f, 0.3f)) / jets * 6.2832f, e = (kind == 1 ? Rnd(0.28f, 0.62f) : Rnd(0.12f, 0.42f)), h = H * Rnd(0.50f, 0.92f) * (HasPlume && H > 8 ? 0.80f : 1) * (1 - 0.35f * e), tone = Rnd(0.8f, 1.3f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                    Add(new Particle { Sheet = Of(Sheet.Mortar, Sheet.Mortar1, _r.Next(3)), Shape = Shape.Jet, Dir = Vector3.Normalize(up * MathF.Cos(e) + d * MathF.Sin(e)), Aspect = Rnd(1.25f, 1.9f), Life = 2.8f * tempo * Rnd(0.85f, 1.1f), Size0 = h * 0.92f, Size1 = h * 1.16f, SizePow = 0.8f, Alpha = 0.95f, FadeOut = 0.75f, Topple = 0.30f, Vel = d * H * 0.06f, Drag = 1, Gain = 1, Tint = dark * tone, Tint1 = Vector3.Lerp(dark * tone, pale, 0.75f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                        Pos = pos + d * H * 0.035f - up * 0.02f * H, Wind = 0.15f, Frame1 = 42, FramePow = 0.52f, Floor = floor }, now + Rnd(0, 0.05f) * tempo);
                }

                // What is left hanging: one tall column of pale dust climbing out of the burst. Small shells, and a missing plume picture, keep the loose puffs.
                bool column = HasPlume && H > 8;
                if (column)
                {
                    int first = _r.Next(2); var cream = Vector3.Lerp(pale, new Vector3(0.52f, 0.49f, 0.44f), 0.45f);
                    for (int i = 0; i < 2; i++)
                    {
                        float h = H * (i == 0 ? Rnd(2.0f, 2.6f) : Rnd(0.95f, 1.3f)), a = Rnd(0, 6.2832f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); var c0 = Vector3.Lerp(dark * 1.25f, cream, i == 0 ? Rnd(0.35f, 0.65f) : 0.25f);
                        Add(new Particle { Sheet = (Sheet)((int)Sheet.Plume0 + (first + i) % 2), Shape = Shape.Upright, Aspect = 2 / Rnd(0.95f, 1.2f), Rot = Rnd(-0.18f, 0.18f), Life = Rnd(7.5f, 10f) * tempo * (i == 0 ? 1 : 0.75f) * SmokeLife, Size0 = h * 0.05f, Size1 = h * 0.29f, SizePow = 0.24f, Alpha = 0.98f, FadeIn = 0.004f, FadeOut = 0.74f, Gain = 1, Tint = c0, Tint1 = cream * Rnd(0.92f, 1.06f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                            Pos = pos + d * H * (i == 0 ? 0.02f : 0.16f), Vel = d * H * 0.02f, Drag = 0.5f, Wind = 0.6f, Frame0 = 0, Frame1 = 31, FramePow = 0.58f, Bias = (i == 0 ? -0.03f : -0.12f) * H, Floor = floor }, now + (0.04f + 0.12f * i) * tempo);
                    }
                    Blanket(pos, H, 0.62f, Vector3.Lerp(dark * 1.3f, pale, 0.6f), cream, 9 * MathF.Min(1, detail + 0.2f), 11f * tempo, 0.35f * tempo, floor, now);
                    Swarm(pos, H, 38 * detail, dark * 0.8f, dark * 1.4f, floor, now);
                }
                int puffs = Math.Max(4, (int)MathF.Round((column ? 4 : 13) * p.Smoke * MathF.Min(1, detail + 0.35f)));
                for (int i = 0; i < puffs; i++)
                {
                    float h = (i + Rnd(0.1f, 0.9f)) / puffs, top = (column ? 0.05f + 0.45f * h : 0.10f + 0.88f * h), k = Rnd(2.6f, 3.4f) / tempo, s = H * (0.05f + 0.075f * h) * Rnd(0.8f, 1.35f);
                    Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(5.5f, 10f) * tempo * SmokeLife, Size0 = s * 0.8f, Size1 = s * 3.3f, SizePow = 0.6f, Alpha = (H > 8 ? 0.64f + 0.12f * h : 0.52f + 0.14f * h) * (column ? 0.6f : 1), FadeIn = 0.10f, FadeOut = H > 8 ? 0.72f : 0.86f, Gain = 1, Tint = dark * Rnd(1f, 1.3f), Tint1 = pale * Rnd(0.9f, 1.05f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                        Rot = Rnd(-0.6f, 0.6f), Spin = Rnd(-0.05f, 0.05f), Pos = pos + new Vector3(Rnd(-0.03f, 0.03f), 0.02f, Rnd(-0.03f, 0.03f)) * H, Vel = new Vector3(Rnd(-0.15f, 0.15f) * (0.4f + h), top, Rnd(-0.15f, 0.15f) * (0.4f + h)) * H * k, Drag = k, Wind = 0.7f + 0.6f * h, Frame0 = 6, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now + 0.1f * tempo);
                }
                Veil(pos, H, 0.34f, Vector3.Lerp(dark * 1.3f, pale, 0.3f), pale, 10 * MathF.Min(1, detail + 0.1f), 8.5f * tempo, 0.35f * tempo, 0.38f, floor, now);
                // Dirt slapped out flat and fast by the burst
                int low = H < 5 ? 0 : Math.Max(4, (int)MathF.Round(9 * MathF.Min(1, detail + 0.2f))); float spin = Rnd(0, 6.2832f);
                for (int i = 0; i < low; i++)
                {
                    float a = spin + (i + Rnd(-0.35f, 0.35f)) / low * 6.2832f, e = Rnd(0.10f, 0.38f), h = H * Rnd(0.15f, 0.29f); var t0 = Vector3.Lerp(dark, pale, Rnd(0.1f, 0.5f));
                    Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + _r.Next(3)), Shape = Shape.Jet, Dir = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)), Aspect = Rnd(1.1f, 1.6f), Life = Rnd(0.9f, 1.5f) * tempo, Size0 = h * 0.75f, Size1 = h * 1.05f, SizePow = 0.45f, Alpha = 0.9f, FadeOut = 0.6f, Gain = 1, Tint = t0, Tint1 = Vector3.Lerp(t0, pale, 0.6f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Pos = pos + up * 0.05f, Wind = 0.2f, Frame1 = 31, FramePow = 0.6f, Bias = Rnd(-0.2f, 0.3f) * R }, now + Rnd(0, 0.03f));
                }
                if (H > 8 && !column && distance < 260)
                {
                    // The hole keeps smoking: a thin trail that stays rooted to the ground while the main cloud drifts off
                    int trail = Math.Max(3, (int)MathF.Round(9 * MathF.Min(1, detail + 0.2f))); var fume = Vector3.Lerp(dark * 1.5f, pale, 0.45f);
                    for (int i = 0; i < trail; i++)
                    {
                        float q = (i + Rnd(0.1f, 0.9f)) / trail, s = H * Rnd(0.045f, 0.070f) * (1.15f - 0.4f * q);
                        Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(4.5f, 6.5f) * SmokeLife, Size0 = s, Size1 = s * 3.3f, SizePow = 0.8f, Alpha = 0.66f * (1.1f - 0.4f * q), FadeIn = 0.10f, FadeOut = 0.75f, Gain = 1, Tint = fume * Rnd(0.85f, 1.1f), Tint1 = pale * 0.95f, Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.15f, 0.15f), Pos = pos + new Vector3(Rnd(-0.03f, 0.03f) * H, s * 0.5f, Rnd(-0.03f, 0.03f) * H), Vel = up * H * Rnd(0.07f, 0.12f), Drag = 0.12f, Wind = 0.7f, Frame0 = 6, Frame1 = 56, FramePow = 0.7f, Floor = floor }, now + 0.7f + 6.5f * q);
                    }
                }
                // Low dust shaken loose along the ground
                int dust = Count(H > 8 ? 17 : 12); float stay = H > 8 ? 1.7f : 1;
                for (int i = 0; i < dust; i++)
                {
                    float a = (i + Rnd(-0.3f, 0.3f)) / dust * MathF.PI * 2, s = (0.15f + H * 0.026f) * Rnd(0.7f, 1.3f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                    Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(2.6f, 5f) * stay * tempo * SmokeLife, Size0 = s * 0.6f, Size1 = s * (H > 8 ? 6f : 4f), SizePow = 0.5f, Alpha = H > 8 ? 0.62f : 0.32f, FadeIn = 0.10f, FadeOut = 0.85f, Gain = 1, Tint = Vector3.Lerp(soil, pale, 0.5f), Tint1 = pale, Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                        Rot = Rnd(-3, 3), Pos = pos + d * H * 0.04f + up * s * 0.4f, Vel = d * H * Rnd(0.45f, 1.0f) + up * Rnd(0.3f, 1.2f), Drag = 2.2f, Wind = 0.8f, Frame0 = 8, Frame1 = 54, FramePow = 0.6f, Floor = floor }, now);
                }
            }

            // Optional pale smoke arcs drawn by flying fragments
            int trails = Arcs <= 0 ? 0 : Count(p.Trails * Arcs);
            for (int i = 0; i < trails; i++)
            {
                float a = Rnd(0, MathF.PI * 2), e = Rnd(0.45f, 1.2f), v = Rnd(15f, 27f) * MathF.Sqrt(R / 4f);
                Add(new Particle { Sheet = Sheet.Streak, Shape = Shape.Trail, Life = Rnd(1.3f, 2.3f) * slow, Size0 = R * 0.03f + 0.04f, Size1 = R * 0.12f + 0.12f, Alpha = 0.95f, FadeOut = 0.7f, Gain = 1, Tint = new Vector3(0.95f, 0.93f, 0.89f), Lit = true, Pos = pos + up * 0.2f * R, Vel = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) * v, Gravity = 9.81f, Drag = 0.35f, Wind = 0.2f, Rot = Rnd(0, 1), Floor = floor }, now);
            }
            int sparks = Count(p.Sparks);
            for (int i = 0; i < sparks; i++)
            {
                float a = Rnd(0, MathF.PI * 2), e = Rnd(-0.1f, 1.35f), v = Rnd(9f, 30f) * MathF.Sqrt(R / 4f);
                Ember(pos + up * 0.15f * R, new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Abs(MathF.Sin(e)), MathF.Sin(a) * MathF.Cos(e)) * v, Rnd(0.25f, 0.9f), 0.9f + 0.05f * R, Rnd(1.6f, 3f), 0.2f, floor, now);
            }
            // Clods and grit raining down around the column
            float fling = MathF.Max(H, R * 1.8f); int clods = grounded ? Count(p.Clods) : 0;
            for (int i = 0; i < clods; i++)
            {
                float a = Rnd(0, MathF.PI * 2), lean = p.Style != Style.Mortar ? Rnd(0.05f, 1.2f) : Rnd(0.02f, 0.42f), v = MathF.Sqrt(2 * 9.81f * fling * Rnd(0.15f, 0.85f)) * 1.1f, s = Rnd(0.02f, 0.07f) * MathF.Sqrt(fling / 10f) * (_r.Next(8) == 0 ? 1.8f : 1f);
                Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(2.2f, 4.2f) * MathF.Max(0.6f, tempo), Size0 = s, Size1 = s, SizePow = 1, Alpha = 1, FadeOut = 0.15f, Gain = 1, Tint = dark * 1.3f, Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-9, 9), Frame0 = _r.Next(4), FramePow = 1, Pos = pos + up * 0.3f, Vel = new Vector3(MathF.Cos(a) * MathF.Sin(lean), MathF.Cos(lean), MathF.Sin(a) * MathF.Sin(lean)) * v, Gravity = 9.81f, Drag = 0.18f, Floor = floor }, now);
            }
            return true;
        }

        // Hand grenade: dark grey smoke punched out of pale dust that is kicked low along the ground.
        void Grenade(Profile p, Vector3 pos, float H, float R, float tempo, float detail, Vector3 soil, Vector3 pale, float floor, float now)
        {
            var up = Vector3.UnitY; int kind = Pick(ref _lastG); float shade = Rnd(0.75f, 1.3f), wide = Rnd(0.88f, 1.15f), S = H * 0.62f, life = 3.8f * tempo; bool flip = _r.Next(2) == 0;
            var smoke = Vector3.Lerp(soil * 0.4f, new Vector3(0.085f, 0.088f, 0.102f), 0.8f) * shade; var grey = Vector3.Lerp(new Vector3(0.34f, 0.34f, 0.36f), pale, 0.35f);
            // pale dust behind, thrown wider than the smoke
            Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Grenade0 : Sheet.Grenade2, Shape = Shape.Upright, Aspect = 0.62f, Life = life * 1.1f, Size0 = S * 1.15f, Size1 = S * 1.4f, SizePow = 0.5f, Alpha = 0.75f, FadeOut = 0.6f, Gain = 1, Tint = pale, Tint1 = pale * 1.08f, Fades = true, Lit = true, Flip = !flip, Pos = pos - up * 0.02f * H, Wind = 0.4f, Frame1 = 63, FramePow = 0.6667f, Bias = -0.5f * R, Floor = floor }, now);
            Add(new Particle { Sheet = (Sheet)((int)Sheet.Grenade0 + kind), Shape = Shape.Upright, Aspect = 1 / wide, Rot = Rnd(-0.08f, 0.08f), Life = life, Size0 = S * wide, Size1 = S * wide * 1.15f, SizePow = 0.5f, Alpha = 1, FadeOut = 0.6f, Gain = 1, Tint = smoke, Tint1 = Vector3.Lerp(smoke * 1.6f, grey, 0.45f), Fades = true, Lit = true, Flip = flip, Pos = pos - up * 0.02f * H, Wind = 0.4f, Frame1 = 63, FramePow = 0.6667f, Bias = 0.1f * R, Floor = floor }, now + 0.01f);
            // low jets of dust, uneven around the circle
            int jets = Math.Max(3, (int)MathF.Round(Rnd(5, 9) * MathF.Min(1, detail + 0.3f))); float turn = Rnd(0, 6.2832f);
            for (int i = 0; i < jets; i++)
            {
                float a = turn + (i + Rnd(-0.4f, 0.4f)) / jets * 6.2832f, e = Rnd(0.12f, 0.75f), h = H * Rnd(0.30f, 0.72f);
                Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + _r.Next(3)), Shape = Shape.Jet, Dir = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)), Aspect = Rnd(0.9f, 1.5f), Life = Rnd(1.2f, 1.9f) * tempo, Size0 = h * 0.85f, Size1 = h * 1.1f, SizePow = 0.6f, Alpha = 0.8f, FadeOut = 0.5f, Gain = 1, Tint = pale * Rnd(0.9f, 1.15f), Lit = true, Flip = _r.Next(2) == 0, Pos = pos + up * 0.05f, Wind = 0.3f, Frame1 = 31, FramePow = 0.8333f, Bias = Rnd(-0.3f, 0.4f) * R }, now + Rnd(0, 0.03f));
            }
            // what is left: grey smoke drifting off over a skirt of dust
            int puffs = Math.Max(4, (int)MathF.Round(Rnd(9, 14) * p.Smoke * MathF.Min(1, detail + 0.35f)));
            for (int i = 0; i < puffs; i++)
            {
                float h = (i + Rnd(0.1f, 0.9f)) / puffs, k = Rnd(1.6f, 2.4f) / tempo, s = H * Rnd(0.08f, 0.14f), a = Rnd(0, 6.2832f), o = kind == 1 ? 0.12f : 0.34f; var t0 = smoke * Rnd(1.2f, 1.8f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(6f, 11f) * tempo * SmokeLife, Size0 = s * 0.7f, Size1 = s * 3.7f, SizePow = 0.6f, Alpha = 0.50f, FadeIn = 0.10f, FadeOut = 0.86f, Gain = 1, Tint = t0, Tint1 = grey * Rnd(0.85f, 1.1f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.6f, 0.6f), Spin = Rnd(-0.08f, 0.08f), Pos = pos + up * 0.10f * H, Vel = new Vector3(MathF.Cos(a) * o, (kind == 1 ? 0.85f : 0.5f) * h + 0.08f, MathF.Sin(a) * o) * H * k, Drag = k, Wind = 0.7f + 0.5f * h, Frame0 = 6, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now + 0.10f * tempo);
            }
            Veil(pos, H, 0.5f, Vector3.Lerp(smoke * 1.7f, pale, 0.35f), Vector3.Lerp(grey, pale, 0.5f), 12 * MathF.Min(1, detail + 0.25f), 7f, 0.25f, 0.34f, floor, now);
            int dust = Math.Max(4, (int)(13 * detail));
            for (int i = 0; i < dust; i++)
            {
                float a = (i + Rnd(-0.35f, 0.35f)) / dust * 6.2832f, s = H * Rnd(0.05f, 0.09f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(5f, 9f) * tempo * SmokeLife, Size0 = s * 0.6f, Size1 = s * 3.4f, SizePow = 0.5f, Alpha = 0.45f, FadeIn = 0.06f, FadeOut = 0.85f, Gain = 1, Tint = pale, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * H * 0.08f + up * s * 0.5f, Vel = d * H * Rnd(0.6f, 1.9f) / tempo + up * 0.2f, Drag = 2.4f / tempo, Wind = 0.8f, Frame0 = 8, Frame1 = 54, FramePow = 0.6f, Floor = floor }, now);
            }
        }

        // Broad, faint smoke rooted at the hole: melts the separate puffs into one body, then leans away on the wind.
        void Veil(Vector3 pos, float h, float wide, Vector3 c0, Vector3 c1, float count, float life, float start, float alpha, float floor, float now)
        {
            int n = Math.Max(3, (int)MathF.Round(count));
            for (int i = 0; i < n; i++)
            {
                float q = (i + Rnd(0.1f, 0.9f)) / n, a = Rnd(0, 6.2832f), o = wide * MathF.Sqrt(Rnd(0, 1)) * (1 - 0.45f * q), s = h * Rnd(0.13f, 0.21f) * (1.1f - 0.25f * q), k = 1.5f; var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                Add(new Particle { Sheet = Sheet.Smoke, Life = life * Rnd(0.75f, 1.25f) * (1.1f - 0.3f * q) * SmokeLife, Size0 = s, Size1 = s * Rnd(2.2f, 3f), SizePow = 0.6f, Alpha = alpha * Rnd(0.8f, 1.15f) * (1.1f - 0.45f * q), FadeIn = 0.12f, FadeOut = 0.82f, Gain = 1, Tint = c0 * Rnd(0.85f, 1.15f), Tint1 = c1 * Rnd(0.92f, 1.08f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.07f, 0.07f),
                    Pos = pos + d * o * h * 0.35f + new Vector3(0, s * 0.45f, 0), Vel = (d * o * 0.65f + new Vector3(0, 0.62f * q * q + 0.03f, 0)) * h * k, Drag = k, Wind = 0.25f + 0.75f * q, Frame0 = 14, Frame1 = 60, FramePow = 0.7f, Bias = Rnd(-0.12f, 0.06f) * h, Floor = floor }, now + start);
            }
        }

        // Dust that settles: a flat, pale sheet spreading over the ground around the hole and lying there after the column has gone.
        void Blanket(Vector3 pos, float h, float wide, Vector3 c0, Vector3 c1, float count, float life, float start, float floor, float now)
        {
            int n = Math.Max(3, (int)MathF.Round(count)); float turn = Rnd(0, 6.2832f), k = 1.4f;
            for (int i = 0; i < n; i++)
            {
                float a = turn + (i + Rnd(-0.35f, 0.35f)) / n * 6.2832f, o = wide * Rnd(0.25f, 1f), s = h * Rnd(0.13f, 0.21f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                Add(new Particle { Sheet = Sheet.Smoke, Shape = Shape.Upright, Aspect = Rnd(0.45f, 0.68f), Life = life * Rnd(0.75f, 1.2f) * SmokeLife, Size0 = s * 0.6f, Size1 = s * 1.8f, SizePow = 0.5f, Alpha = 0.50f, FadeIn = 0.16f, FadeOut = 0.74f, Gain = 1, Tint = c0 * Rnd(0.9f, 1.1f), Tint1 = c1 * Rnd(0.94f, 1.06f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                    Pos = pos + d * o * h * 0.25f - Vector3.UnitY * s * 0.05f, Vel = d * o * h * 0.6f * k, Drag = k, Wind = 0.12f, Frame0 = 16, Frame1 = 60, FramePow = 0.7f, Bias = Rnd(0, 0.1f) * h, Floor = floor - 0.2f * h }, now + start * Rnd(0.6f, 1.4f));
            }
        }

        // Clods flung out into the open sky on every side in loose bunches, large enough to be made out one by one.
        void Swarm(Vector3 pos, float h, float count, Vector3 c0, Vector3 c1, float floor, float now)
        {
            int n = (int)count, bunches = 5; float turn = Rnd(0, 6.2832f); if (n <= 0) return;
            for (int i = 0; i < n; i++)
            {
                int b = i % bunches; bool loose = _r.Next(3) == 0; float a = loose ? Rnd(0, 6.2832f) : turn + b * 1.2566f + Rnd(-0.38f, 0.38f), e = loose ? Rnd(0.35f, 1.35f) : 0.75f + 0.12f * (b % 3) + Rnd(-0.28f, 0.28f), v = MathF.Sqrt(2 * 9.81f * h * Rnd(0.35f, 1.15f)), q = Rnd(0, 1), s = (0.045f + 0.12f * q * q * q) * MathF.Sqrt(h / 18f);
                Add(new Particle { Sheet = Sheet.Clod, Life = 2 * v * MathF.Sin(e) / 9.81f + 0.5f, Size0 = s, Size1 = s, Alpha = 1, FadeOut = 0.06f, Gain = 1, Tint = Vector3.Lerp(c0, c1, Rnd(0, 1)), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-9, 9), Frame0 = _r.Next(4), Pos = pos + Vector3.UnitY * 0.3f, Vel = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) * v, Gravity = 9.81f, Drag = 0.10f, Floor = floor }, now + Rnd(0, 0.05f));
            }
        }

        // Every glowing speck goes through here. Most are tiny and dim, a few are bright; they lose speed and cool down on the way.
        void Ember(Vector3 pos, Vector3 vel, float life, float size, float drag, float bias, float floor, float birth)
        {
            float q = Rnd(0, 1), s = (0.008f + 0.020f * q * q * q) * size; Add(new Particle { Sheet = Sheet.Spark, Shape = Shape.Spark, Life = life * (0.7f + 0.5f * q), Size0 = s, Size1 = s * 0.5f, SizePow = 1, Alpha = 1, FadeOut = 0.45f, Gain = 0.55f + 0.75f * q, Pos = pos, Vel = vel, Gravity = 9.81f, Drag = drag, Bias = bias, Floor = floor }, birth);
        }

        // Glowing fragments: a fast swarm, denser towards one side, with dust spurting up where pieces strike the ground.
        void Shrapnel(Profile p, Vector3 pos, float H, float R, float detail, Vector3 pale, float floor, float now)
        {
            float heavy = Rnd(0, 6.2832f); var up = Vector3.UnitY; int pieces = (int)(p.Frags * 1.3f * detail);
            for (int i = 0; i < pieces; i++)
            {
                bool beam = _r.Next(100) < 45; float a = beam ? heavy + (Rnd(-1, 1) + Rnd(-1, 1)) * 0.55f : Rnd(0, 6.2832f), e = H > 0 ? 0.02f + 1.35f * MathF.Pow(Rnd(0, 1), 1.7f) : MathF.Asin(Rnd(-1, 1)), v = (12f + 50f * MathF.Pow(Rnd(0, 1), 1.6f)) * MathF.Sqrt(R / 1.8f);
                var dir = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e));
                Ember(pos + up * 0.12f * R, dir * v, Rnd(0.4f, 1.5f), 1.1f, Rnd(2f, 4f), 0.3f, floor, now + Rnd(0, 0.012f));
            }
            if (H <= 0) return;
            int hits = (int)(Rnd(10, 17) * MathF.Min(1, detail));
            for (int i = 0; i < hits; i++)
            {
                float a = _r.Next(100) < 45 ? heavy + Rnd(-0.8f, 0.8f) : Rnd(0, 6.2832f), d = R * (0.8f + 4.2f * MathF.Sqrt(Rnd(0, 1))), h = Rnd(0.16f, 0.42f) * MathF.Sqrt(R / 1.8f); var o = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + _r.Next(3)), Shape = Shape.Jet, Hug = true, Dir = Vector3.Normalize(up + o * Rnd(0, 0.5f)), Aspect = Rnd(0.45f, 0.8f), Life = Rnd(0.35f, 0.65f), Size0 = h * 0.85f, Size1 = h * 1.1f, SizePow = 0.6f, Alpha = 0.85f, FadeOut = 0.45f, Gain = 1, Tint = pale * 0.8f, Lit = true, Flip = _r.Next(2) == 0, Pos = pos + o * d, Wind = 0.2f, Frame1 = 31, FramePow = 0.8333f }, now + d / 38f);
            }
        }

        // The crack of a tank or field gun's HE shell: a hard flash, white-hot streaks and dark lumps thrown fast.
        void Crack(Profile p, Vector3 pos, float H, float R, float slow, float detail, float floor, float now)
        {
            var up = Vector3.UnitY; float big = Rnd(0.8f, 1.25f) * MathF.Sqrt(p.Snap);
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.075f + 0.005f * R, Size0 = R * 0.8f * big, Size1 = R * 1.5f * big, SizePow = 0.4f, Alpha = 0.6f, FadeOut = 1f, Gain = 5f, Tint = new Vector3(1f, 0.78f, 0.46f), Pos = pos + up * R * 0.35f, Bias = R }, now);
            int balls = p.Style == Style.Artillery && H > 0 ? 0 : _r.Next(3, 5); // heavy shells bring their own fire
            for (int i = 0; i < balls; i++)
            {
                float s = R * Rnd(0.45f, 0.78f) * big;
                bool own = HasArt && i > 0;
                Add(new Particle { Sheet = own ? Sheet.Burst : _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.32f, 0.55f) * slow, Size0 = s * 0.7f, Size1 = s * 1.5f, SizePow = 0.3f, Alpha = 1, FadeOut = 0.7f, Gain = FireGain * 1.3f, Tint = own ? new Vector3(2.0f, 1.7f, 1.4f) : Vector3.One, Tint1 = new Vector3(0.6f, 0.33f, 0.2f), Fades = own, Lit = !own, Flip = _r.Next(2) == 0, Rot = Rnd(-0.6f, 0.6f), Pos = pos + new Vector3(Rnd(-0.4f, 0.4f), Rnd(0.2f, 0.6f), Rnd(-0.4f, 0.4f)) * R, Vel = up * Rnd(2f, 6f), Drag = 2, Frame0 = 2, Frame1 = 44, FramePow = 0.7f, Bias = R * 0.5f, Floor = floor }, now);
            }
            int streaks = (int)(70 * p.Snap * detail); float heavy = Rnd(0, 6.2832f);
            for (int i = 0; i < streaks; i++)
            {
                float a = _r.Next(3) == 0 ? heavy + Rnd(-0.7f, 0.7f) : Rnd(0, 6.2832f), e = 0.05f + 1.4f * Rnd(0, 1), v = (16f + 58f * MathF.Pow(Rnd(0, 1), 1.5f)) * MathF.Sqrt(R / 4f);
                Ember(pos + up * 0.2f * R, new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) * v, Rnd(0.2f, 0.9f), 1.25f, Rnd(1.8f, 3.6f), R * 0.4f, floor, now);
            }
        }

        // Tank or anti-tank HE: everything happens in a few metres. A dense black burst, lumps thrown hard, a pressure ring that stops short, then it is over.
        void Punch(Profile p, Vector3 pos, float H, float R, float detail, Vector3 soil, Vector3 pale, float floor, float now)
        {
            bool ground = H > 0; float h = ground ? H : p.Column * SizeMul * 0.75f, tempo = MathF.Sqrt(h / 13f) * Rnd(0.9f, 1.1f), wide = Rnd(0.9f, 1.15f), S = h * 0.56f; var up = Vector3.UnitY; int kind = Pick(ref _lastH); bool flip = _r.Next(2) == 0;
            var black = Vector3.Lerp(soil * 0.25f, new Vector3(0.040f, 0.040f, 0.046f), 0.7f) * Rnd(0.8f, 1.25f); var grey = new Vector3(0.25f, 0.265f, 0.30f);
            // ragged crown of jets with a solid heart in front: three pairings
            var crown = kind == 0 ? Sheet.Mortar1 : kind == 1 ? Sheet.Grenade1 : Sheet.Grenade2; var heart = kind == 0 ? Sheet.Grenade2 : kind == 1 ? Sheet.Mortar1 : Sheet.Grenade1;
            Add(new Particle { Sheet = crown, Shape = Shape.Upright, Aspect = 1 / wide, Rot = Rnd(-0.14f, 0.14f), Life = 2.5f * tempo, Size0 = S * wide, Size1 = S * wide * 1.12f, SizePow = 0.4f, Alpha = 1, FadeOut = 0.6f, Gain = 1, Tint = black, Tint1 = Vector3.Lerp(black * 1.8f, grey, 0.35f), Fades = true, Lit = true, Flip = flip, Pos = pos - up * 0.03f * h, Wind = 0.4f, Frame1 = 63, FramePow = 0.60f, Bias = 0.1f * R, Floor = floor }, now + 0.02f);
            Add(new Particle { Sheet = heart, Shape = Shape.Upright, Aspect = Rnd(0.8f, 1f), Rot = Rnd(-0.12f, 0.12f), Life = 2.8f * tempo, Size0 = S * 0.74f, Size1 = S * 0.9f, SizePow = 0.4f, Alpha = 1, FadeOut = 0.6f, Gain = 1, Tint = black * 1.25f, Tint1 = Vector3.Lerp(black * 2f, grey, 0.45f), Fades = true, Lit = true, Flip = !flip, Pos = pos - up * 0.03f * h, Wind = 0.4f, Frame1 = 63, FramePow = 0.60f, Bias = 0.3f * R, Floor = floor }, now + 0.03f);
            // lumps of earth and wreckage thrown hard and low
            int lumps = (int)(34 * detail); float heavy = Rnd(0, 6.2832f);
            for (int i = 0; i < lumps; i++)
            {
                float a = _r.Next(5) < 2 ? heavy + Rnd(-0.6f, 0.6f) : Rnd(0, 6.2832f), e = Rnd(0.15f, 1.25f), v = Rnd(8f, 21f) * MathF.Sqrt(R / 2.7f), s = Rnd(0.035f, 0.10f) * (_r.Next(7) == 0 ? 1.7f : 1);
                Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(1.2f, 2.6f), Size0 = s, Size1 = s, SizePow = 1, Alpha = 1, FadeOut = 0.15f, Gain = 1, Tint = black * Rnd(1f, 2.2f), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-16, 16), Frame0 = _r.Next(4), Pos = pos + up * 0.25f, Vel = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) * v, Gravity = 9.81f, Drag = 0.3f, Floor = floor }, now + 0.02f);
            }
            // pressure ring: dust slapped off the ground, stopping dead a few metres out
            int ring = ground ? Math.Max(8, (int)(22 * MathF.Min(1, detail))) : 0;
            for (int i = 0; i < ring; i++)
            {
                float a = (i + Rnd(-0.3f, 0.3f)) / ring * 6.2832f, s = R * Rnd(0.13f, 0.20f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(0.8f, 1.5f), Size0 = s * 0.6f, Size1 = s * 2f, SizePow = 0.5f, Alpha = 0.50f, FadeOut = 0.95f, Gain = 1, Tint = pale, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * R * 0.2f + up * s * 0.4f, Vel = d * R * Rnd(10f, 12.5f), Drag = 8f, Wind = 0.3f, Frame0 = 8, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now);
            }
            // blue-grey smoke left standing over the spot
            int puffs = Math.Max(4, (int)MathF.Round(Rnd(8, 12) * p.Smoke * MathF.Min(1, detail + 0.35f)));
            for (int i = 0; i < puffs; i++)
            {
                float q = (i + Rnd(0.1f, 0.9f)) / puffs, k = Rnd(1.2f, 1.9f), s = h * Rnd(0.09f, 0.14f), a = Rnd(0, 6.2832f); var t0 = Vector3.Lerp(black * 2f, grey, 0.35f) * Rnd(0.85f, 1.2f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(3.5f, 6.5f) * SmokeLife, Size0 = s * 0.7f, Size1 = s * 3.2f, SizePow = 0.6f, Alpha = 0.50f, FadeIn = 0.08f, FadeOut = 0.86f, Gain = 1, Tint = t0, Tint1 = grey * Rnd(0.9f, 1.25f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.6f, 0.6f), Spin = Rnd(-0.08f, 0.08f), Pos = pos + up * 0.12f * h, Vel = new Vector3(MathF.Cos(a) * 0.13f, 0.08f + 0.62f * q, MathF.Sin(a) * 0.13f) * h * k, Drag = k, Wind = 0.6f + 0.5f * q, Frame0 = 6, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now + 0.12f);
            }
            Veil(pos, h, 0.42f, Vector3.Lerp(black * 2.2f, grey, 0.4f), Vector3.Lerp(grey * 1.2f, pale, 0.4f), 15 * MathF.Min(1, detail + 0.25f), 8.5f, 0.2f, 0.36f, floor, now);
        }

        // A plane's fuel going up: rolling orange fire that climbs into black oily smoke, burning fuel splashed along the ground, wreckage trailing smoke.
        void Petrol(Profile p, Vector3 pos, float H, float R, float slow, float detail, Vector3 pale, float floor, float now)
        {
            bool ground = H > 0; var up = Vector3.UnitY; float turn = Rnd(0, 6.2832f); var along = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var oil = new Vector3(0.050f, 0.046f, 0.043f);
            Sheet Flame() => _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1;
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.5f, Size0 = R * 1.6f, Size1 = R * 2.8f, SizePow = 0.4f, Alpha = 0.45f, FadeOut = 1f, Gain = 3f, Tint = new Vector3(1f, 0.52f, 0.18f), Pos = pos + up * R * 0.5f, Bias = R }, now);
            // main body: lobes going off one after another, the first ones largest
            int lobes = _r.Next(6, 9);
            for (int i = 0; i < lobes; i++)
            {
                float q = i / (float)lobes, s = R * (i == 0 ? Rnd(1.05f, 1.25f) : Rnd(0.50f, 0.90f)), o = i == 0 ? 0 : Rnd(-0.75f, 0.75f); var off = along * o + new Vector3(-along.Z, 0, along.X) * Rnd(-0.4f, 0.4f) * (i == 0 ? 0 : 1);
                Add(new Particle { Sheet = Flame(), Life = Rnd(2.6f, 3.9f) * slow, Size0 = s * 0.55f, Size1 = s * 1.45f, SizePow = 0.36f, Alpha = 1, FadeIn = 0.004f, FadeOut = 0.35f, Gain = FireGain * 1.1f, Tint = Vector3.One, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.4f, 0.4f), Spin = Rnd(-0.05f, 0.05f), Pos = pos + (off + up * (0.35f + (i == 0 ? 0.15f : Rnd(0, 0.5f)))) * R, Vel = (off * Rnd(0.3f, 0.7f) + up * (i < 3 ? Rnd(0.45f, 0.75f) : Rnd(0.05f, 0.40f))) * R * (ground ? 1 : 0.5f), Drag = 1.1f, Wind = 0.6f, Frame1 = 63, FramePow = 0.82f, Bias = R * Rnd(0, 0.4f), Floor = floor }, now + q * q * 0.45f);
            }
            if (ground)
            {
                // fuel splashed outwards along the ground, then pools that keep burning for a while
                int splash = Math.Max(4, (int)(9 * MathF.Min(1, detail)));
                for (int i = 0; i < splash; i++)
                {
                    float a = Rnd(0, 6.2832f), s = R * Rnd(0.18f, 0.34f); var d = Vector3.Normalize(new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) + along * Rnd(-0.9f, 0.9f) + along * 0.01f);
                    Add(new Particle { Sheet = Flame(), Hug = true, Life = Rnd(1.0f, 1.8f) * slow, Size0 = s * 0.6f, Size1 = s * 1.5f, SizePow = 0.4f, Alpha = 1, FadeOut = 0.5f, Gain = FireGain, Tint = Vector3.One, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.5f, 0.5f), Pos = pos + up * s * 0.6f, Vel = d * R * Rnd(1.6f, 3.4f) + up * 0.6f, Drag = 2.2f, Frame0 = 2, Frame1 = 58, FramePow = 0.8f, Bias = R * 0.2f, Floor = floor }, now + Rnd(0, 0.12f));
                }
                int pools = (int)(34 * MathF.Min(1, detail));
                for (int i = 0; i < pools; i++)
                {
                    float q = i / (float)pools, s = R * Rnd(0.20f, 0.36f) * (1.1f - 0.5f * q), a = Rnd(0, 6.2832f), o = R * Rnd(0.1f, 0.9f);
                    Add(new Particle { Sheet = HasArt ? (i % 3 == 0 ? Sheet.Burst : Sheet.Blaze) : Flame(), Hug = true, Life = Rnd(0.8f, 1.4f), Size0 = s * (HasArt ? 1.1f : 0.6f), Size1 = s * (HasArt ? 2.0f : 1.15f), SizePow = 0.5f, Alpha = 0.95f, FadeIn = 0.12f, FadeOut = 0.5f, Gain = FireGain, Tint = HasArt && i % 3 != 0 ? new Vector3(2.3f, 2.0f, 1.7f) : Vector3.One, Lit = !HasArt, Flip = _r.Next(2) == 0, Rot = Rnd(-0.3f, 0.3f), Pos = pos + along * o * MathF.Cos(a) + new Vector3(-along.Z, 0, along.X) * (o * 0.5f * MathF.Sin(a)) + up * s * 0.7f, Vel = up * Rnd(1f, 2.4f), Drag = 0.5f, Wind = 0.5f, Frame0 = 4, Frame1 = 46, FramePow = 1f, Bias = R * 0.1f, Floor = floor }, now + 0.5f + 4.2f * q);
                }
                int dust = (int)(10 * detail);
                for (int i = 0; i < dust; i++)
                {
                    float a = (i + Rnd(-0.35f, 0.35f)) / dust * 6.2832f, s = R * Rnd(0.14f, 0.24f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                    Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(3f, 5f) * SmokeLife, Size0 = s * 0.6f, Size1 = s * 2.8f, SizePow = 0.5f, Alpha = 0.38f, FadeIn = 0.05f, FadeOut = 0.85f, Gain = 1, Tint = pale * 0.85f, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * R * 0.3f + up * s * 0.5f, Vel = d * R * Rnd(1.5f, 2.8f), Drag = 2f, Wind = 0.8f, Frame0 = 8, Frame1 = 54, FramePow = 0.6f, Floor = floor }, now);
                }
            }
            // black smoke rolling up out of the fire
            int puffs = Math.Max(6, (int)MathF.Round(Rnd(17, 21) * p.Smoke * MathF.Min(1, detail + 0.3f)));
            for (int i = 0; i < puffs; i++)
            {
                float q = (i + Rnd(0, 1f)) / puffs, s = R * Rnd(0.38f, 0.60f), k = Rnd(0.45f, 0.7f); var t0 = oil * Rnd(0.8f, 1.3f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(8f, 13f) * SmokeLife, Size0 = s * 0.7f, Size1 = s * 2.5f, SizePow = 0.55f, Alpha = 0.80f, FadeIn = 0.07f, FadeOut = 0.75f, Gain = 1, Tint = t0, Tint1 = t0 * 1.8f + new Vector3(0.03f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.6f, 0.6f), Spin = Rnd(-0.07f, 0.07f), Pos = pos + (along * Rnd(-0.5f, 0.5f) + up * Rnd(0.2f, ground ? 0.5f : 0.9f)) * R, Vel = new Vector3(Rnd(-0.16f, 0.16f), ground ? 0.12f + 0.95f * (1 - q) : Rnd(0.1f, 0.5f), Rnd(-0.16f, 0.16f)) * R * 1.5f * k, Drag = k * 0.7f, Wind = 1, Frame1 = 54, FramePow = 0.55f, Floor = floor }, now + 0.35f + 3.8f * q * (ground ? 1 : 0.3f));
            }
            // burning wreckage: a bright head with black smoke drawn behind it
            int wreck = Math.Max(3, (int)(p.Trails * MathF.Min(1, detail)));
            for (int i = 0; i < wreck; i++)
            {
                float a = Rnd(0, 6.2832f), e = Rnd(0.35f, 1.2f), v = Rnd(11f, 24f), life = Rnd(1.4f, 2.6f); var vel = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) * v;
                Add(new Particle { Sheet = Sheet.Streak, Shape = Shape.Trail, Life = life, Size0 = 0.12f, Size1 = 0.55f, Alpha = 0.75f, FadeOut = 0.6f, Gain = 1, Tint = oil * 1.6f, Lit = true, Pos = pos + up * 0.3f * R, Vel = vel, Gravity = 9.81f, Drag = 0.35f, Wind = 0.2f, Rot = Rnd(0, 1), Floor = floor }, now);
                Add(new Particle { Sheet = Sheet.Glow, Life = life, Size0 = 0.42f, Size1 = 0.20f, SizePow = 1, Alpha = 1, FadeOut = 0.5f, Gain = 4f, Tint = new Vector3(1f, 0.50f, 0.14f), Pos = pos + up * 0.3f * R, Vel = vel, Gravity = 9.81f, Drag = 0.35f, Wind = 0.2f, Bias = 0.2f, Floor = floor }, now);
            }
        }

        // A vehicle hit badly: white flash, a shower of golden sparks, flames no taller than the hull, then a fire that keeps burning under black smoke.
        void Burn(Profile p, Vector3 pos, float R, float detail, float now)
        {
            float f = p.Fire; var up = Vector3.UnitY; float turn = Rnd(0, 6.2832f); var along = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var across = new Vector3(-along.Z, 0, along.X); var oil = new Vector3(0.045f, 0.042f, 0.040f); float few = MathF.Min(1, detail + 0.25f);
            Vector3 Spot(float k) => (along * Rnd(-1, 1) + across * Rnd(-0.6f, 0.6f)) * R * k;
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.10f, Size0 = R * 0.3f, Size1 = R * 0.75f, SizePow = 0.4f, Alpha = 0.8f, FadeOut = 1f, Gain = 6f, Tint = new Vector3(1f, 0.88f, 0.66f), Pos = pos + up * R * 0.15f, Bias = R }, now);
            // sparks pour out for a moment, arc over and rain down
            int sparks = (int)(260 * (0.75f + 0.4f * f) * detail); var lean = Vector3.Normalize(up + along * Rnd(-0.6f, 0.6f));
            for (int i = 0; i < sparks; i++)
            {
                float a = Rnd(0, 6.2832f), e = MathF.Asin(Rnd(-0.1f, 1f)), v = (2f + 13f * MathF.Pow(Rnd(0, 1), 1.4f)) * (0.7f + 0.3f * f), late = _r.Next(2) == 0 ? Rnd(0.05f, 0.7f) : Rnd(0, 0.05f);
                var dir = Vector3.Normalize(new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) + lean * 0.35f);
                Ember(pos + Spot(0.12f) + up * 0.1f * R, dir * v, Rnd(0.5f, 1.8f), 1, Rnd(0.8f, 2f), 0.3f, float.MinValue, now + late);
            }
            // smoke knocked out of every gap
            int puff = Math.Max(3, (int)(8 * few));
            for (int i = 0; i < puff; i++)
            {
                float a = (i + Rnd(-0.3f, 0.3f)) / puff * 6.2832f, s = R * Rnd(0.18f, 0.30f), k = Rnd(0.24f, 0.40f); var d = new Vector3(MathF.Cos(a), Rnd(0.1f, 0.9f), MathF.Sin(a));
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(1.8f, 3.6f) * SmokeLife, Size0 = s * 0.6f, Size1 = s * 3f, SizePow = 0.5f, Alpha = 0.55f, FadeIn = 0.04f, FadeOut = 0.88f, Gain = 1, Tint = new Vector3(k), Tint1 = new Vector3(k * 1.15f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.2f, 0.2f), Pos = pos + d * R * 0.2f, Vel = d * R * Rnd(1.2f, 2.6f), Drag = 2.2f, Wind = 0.8f, Frame0 = 6, Frame1 = 56, FramePow = 0.6f }, now + Rnd(0, 0.05f));
            }
            // the flare itself
            int lobes = f > 0.7f ? _r.Next(4, 6) : _r.Next(2, 4);
            for (int i = 0; i < lobes; i++)
            {
                float s = R * (i == 0 ? 0.62f : Rnd(0.30f, 0.50f)) * (0.55f + 0.5f * f);
                if (HasArt) Add(new Particle { Sheet = Sheet.Burst, Life = Rnd(0.8f, 1.35f) * (0.7f + 0.4f * f), Size0 = s * 0.8f, Size1 = s * 1.6f, SizePow = 0.4f, Alpha = 1, FadeIn = 0.02f, FadeOut = 0.4f, Gain = FireGain, Tint = new Vector3(1.05f, 0.80f, 0.70f), Tint1 = new Vector3(0.75f, 0.52f, 0.45f), Fades = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.7f, 0.7f), Pos = pos + Spot(0.35f * f) + up * s * 0.5f, Vel = up * Rnd(1.6f, 3.6f) + Spot(0.3f), Drag = 1.2f, Wind = 0.5f, Frame0 = 5, Frame1 = 46, FramePow = 0.8f, Bias = 0.2f * R }, now + Rnd(0, 0.16f) * i);
                else Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.8f, 1.35f) * (0.7f + 0.4f * f), Size0 = s * 0.55f, Size1 = s * 1.35f, SizePow = 0.4f, Alpha = 1, FadeIn = 0.01f, FadeOut = 0.45f, Gain = FireGain, Tint = Vector3.One, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.5f, 0.5f), Pos = pos + Spot(0.35f * f) + up * s * 0.5f, Vel = up * Rnd(1.6f, 3.6f) + Spot(0.3f), Drag = 1.2f, Wind = 0.5f, Frame0 = 2, Frame1 = 60, FramePow = 0.8f, Bias = 0.2f * R }, now + Rnd(0, 0.16f) * i);
            }
            // steady fire: tongues licking up, dying down towards the end
            float last = 3.5f + 5.5f * f;
            if (HasArt)
            {
                // The game's own flames. Small licks keep the seat of the fire alive; now and then a larger body of flame rolls up and breaks apart.
                int licks = (int)(last * 12 * few), rolls = (int)(last * 3f * few);
                for (int i = 0; i < licks + rolls; i++)
                {
                    bool roll = i >= licks; float q = (roll ? i - licks + Rnd(0, 1) : i + Rnd(0, 1)) / (roll ? rolls : licks), die = 1.1f - 0.6f * q * q, s = R * (roll ? Rnd(0.45f, 0.68f) : 0.30f + 0.36f * Rnd(0, 1) * Rnd(0, 1)) * (0.65f + 0.5f * f) * die * 1.05f;
                    Add(new Particle { Sheet = roll ? Sheet.Burst : Sheet.Blaze, Shape = Shape.Jet, Dir = Vector3.Normalize(up + new Vector3(Rnd(-0.30f, 0.30f), 0, Rnd(-0.30f, 0.30f)) + Wind * 0.25f), Aspect = roll ? Rnd(1.5f, 1.9f) : Rnd(1.1f, 1.7f), Life = roll ? Rnd(0.8f, 1.15f) : Rnd(0.65f, 1.0f), Size0 = s * 0.75f, Size1 = s * 1.3f, SizePow = 0.8f, Alpha = roll ? 0.9f : 1, FadeIn = 0.12f, FadeOut = 0.45f, Gain = FireGain * Rnd(0.85f, 1.15f), Tint = roll ? new Vector3(0.90f, 0.66f, 0.60f) : new Vector3(1.6f, 1.35f, 1.15f), Tint1 = roll ? new Vector3(0.8f, 0.58f, 0.5f) : new Vector3(1.3f, 0.95f, 0.7f), Fades = true, Flip = _r.Next(2) == 0,
                        Pos = pos + Spot(0.15f + 0.36f * f) - up * s * 0.40f, Vel = up * Rnd(0.7f, 1.7f) * (0.7f + 0.4f * f), Wind = 0.5f, Frame0 = roll ? Rnd(2, 6) : Rnd(8, 14), Frame1 = roll ? 40 : 48, FramePow = 1, Bias = Rnd(0, 0.25f) * R }, now + 0.10f + last * q);
                }
            }
            else { int tongues = (int)(last * 20 * few);
            for (int i = 0; i < tongues; i++)
            {
                float q = (i + Rnd(0, 1)) / tongues, h = R * (0.26f + 0.46f * Rnd(0, 1) * Rnd(0, 1)) * (0.55f + 0.6f * f) * (1.1f - 0.6f * q * q), hot = Rnd(0.8f, 1.25f);
                Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + _r.Next(2)), Shape = Shape.Jet, Dir = Vector3.Normalize(up + new Vector3(Rnd(-0.25f, 0.25f), 0, Rnd(-0.25f, 0.25f)) + Wind * 0.25f), Aspect = Rnd(0.6f, 1.05f), Life = Rnd(0.30f, 0.62f), Size0 = h * 0.8f, Size1 = h * 1.25f, SizePow = 0.7f, Alpha = 0.62f, FadeIn = 0.15f, FadeOut = 0.75f, Gain = FireGain * hot, Tint = new Vector3(2.4f, 1.05f, 0.22f), Tint1 = new Vector3(1.25f, 0.25f, 0.02f), Fades = true, Flip = _r.Next(2) == 0, Pos = pos + Spot(0.15f + 0.38f * f), Vel = up * Rnd(0.8f, 2.2f), Wind = 0.4f, Frame0 = 5, Frame1 = 27, FramePow = 1, Bias = 0.1f }, now + 0.12f + last * q);
            } }
            // black smoke rolling off it for as long as it burns
            int smokes = Math.Max(5, (int)((32 + 20 * f) * p.Smoke * few));
            for (int i = 0; i < smokes; i++)
            {
                float q = (i + Rnd(0, 1)) / smokes, s = R * Rnd(0.20f, 0.34f) * (0.7f + 0.4f * f); var t0 = oil * Rnd(0.8f, 1.5f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(4f, 7.5f) * SmokeLife, Size0 = s * 0.6f, Size1 = s * 4.2f, SizePow = 0.7f, Alpha = 0.72f, FadeIn = 0.08f, FadeOut = 0.85f, Gain = 1, Tint = t0, Tint1 = t0 * 2f + new Vector3(0.05f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-1, 1), Spin = Rnd(-0.15f, 0.15f), Pos = pos + Spot(0.25f) + up * R * 0.25f, Vel = up * Rnd(1.6f, 2.5f) + Spot(0.10f), Drag = 0.30f, Wind = 1.3f, Frame0 = 4, Frame1 = 56, FramePow = 0.6f }, now + 0.15f + (last + 1.5f) * q);
            }
        }

        // Heavy shell, after film of real ones: a near-black mass throwing thick ragged fingers, warm earth showing through it, fire caught inside for a moment,
        // big clods tumbling out a second later, and then a broad brown haze over the whole area rather than a neat column. Lopsided on purpose.
        void Shell(Profile p, Vector3 pos, float H, float R, float tempo, float slow, float detail, Vector3 dark, Vector3 pale, float floor, float now)
        {
            var up = Vector3.UnitY; float S = H * 0.62f; int kind = Pick(ref _lastA); float wide = Rnd(0.9f, 1.15f); bool flip = _r.Next(2) == 0; float few = MathF.Min(1, detail + 0.25f), heavy = Rnd(0, 6.2832f);
            var black = Vector3.Lerp(dark * 0.20f, new Vector3(0.020f, 0.018f, 0.017f), 0.4f); var earth = dark * new Vector3(0.86f, 0.68f, 0.52f); var haze = Vector3.Lerp(earth * 1.5f, pale, 0.45f);
            // The main mass. Its picture stops at full reach and thins out there; it never sinks back.
            Add(new Particle { Sheet = Of(Sheet.Artillery, Sheet.Artillery1, kind), Shape = Shape.Upright, Aspect = Rnd(0.95f, 1.12f) / wide, Rot = Rnd(-0.07f, 0.07f), Life = 2.5f * tempo, Size0 = S * wide * 0.74f, Size1 = S * wide * 0.96f, SizePow = 0.5f, Alpha = 1, FadeOut = 0.66f, Gain = 1, Tint = black, Tint1 = Vector3.Lerp(black, earth, 0.45f), Fades = true, Lit = true, Flip = flip, Pos = pos - up * 0.02f * H, Wind = 0.3f, Frame1 = 46, FramePow = 0.55f, Floor = floor }, now);
            // Further masses in real directions, bunched towards one side. Every third is bare earth, which gives the brown streaks.
            int masses = Math.Max(3, (int)MathF.Round(6 * few));
            for (int i = 0; i < masses; i++)
            {
                float a = heavy + (i == 0 ? 0 : (i + Rnd(-0.35f, 0.35f)) / masses * 6.2832f), side = 0.5f + 0.5f * MathF.Cos(a - heavy), e = Rnd(0.32f, 0.78f) + 0.28f * side, h = H * Rnd(0.50f, 0.72f) * (0.78f + 0.38f * side); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); bool bare = i % 2 == 1; var t0 = bare ? Vector3.Lerp(earth, pale, Rnd(0.15f, 0.6f)) : Vector3.Lerp(black, earth, Rnd(0.1f, 0.4f));
                Add(new Particle { Sheet = Of(Sheet.Artillery, Sheet.Artillery1, _r.Next(3)), Shape = Shape.Jet, Dir = Vector3.Normalize(up * MathF.Cos(e) + d * MathF.Sin(e)), Aspect = Rnd(1.1f, 1.5f), Life = 2.2f * tempo * Rnd(0.85f, 1.15f), Size0 = h * 0.92f, Size1 = h * 1.16f, SizePow = 0.5f, Alpha = bare ? 0.85f : 0.97f, FadeOut = 0.70f, Topple = 0.28f, Vel = d * H * 0.09f, Drag = 1, Gain = 1, Tint = t0, Tint1 = Vector3.Lerp(t0, haze, bare ? 0.75f : 0.45f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                    Pos = pos + d * H * 0.03f - up * 0.02f * H, Wind = 0.15f, Frame1 = 46, FramePow = 0.55f, Bias = bare ? 0.12f * H : 0, Floor = floor }, now + Rnd(0, 0.06f) * tempo);
            }
            // The plume: a tight ball of smoke that outruns the dirt and stays standing as a column long after it. Its colour differs from shell to shell.
            if (HasPlume)
            {
                int tone = _r.Next(10); var soot = new Vector3(0.030f, 0.029f, 0.030f); var brown = new Vector3(0.150f, 0.128f, 0.108f); var white = new Vector3(0.43f, 0.43f, 0.44f);
                var c0 = (tone < 4 ? soot : tone < 8 ? brown : white) * Rnd(0.85f, 1.2f); var c1 = tone < 4 ? Vector3.Lerp(c0, brown, 0.6f) : tone < 8 ? c0 * 1.6f : c0 * 0.95f; int first = _r.Next(2), heads = few > 0.8f ? 2 : 1;
                for (int i = 0; i < heads; i++)
                {
                    float h = H * (i == 0 ? Rnd(2.0f, 2.6f) : Rnd(0.95f, 1.3f)), a = heavy + 2.2f + Rnd(-0.6f, 0.6f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                    Add(new Particle { Sheet = (Sheet)((int)Sheet.Plume0 + (first + i) % 2), Shape = Shape.Upright, Aspect = 2 / Rnd(0.95f, 1.15f), Rot = Rnd(-0.16f, 0.16f), Life = Rnd(7f, 9.5f) * tempo * (i == 0 ? 1 : 0.8f) * SmokeLife, Size0 = h * 0.05f, Size1 = h * 0.29f, SizePow = 0.24f, Alpha = 1f, FadeIn = 0.004f, FadeOut = 0.72f, Gain = 1, Tint = i == 0 ? c0 : Vector3.Lerp(c0, brown, 0.5f), Tint1 = i == 0 ? c1 : Vector3.Lerp(c1, haze, 0.5f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                        Pos = pos + d * H * (i == 0 ? 0.03f : 0.17f), Vel = d * H * 0.02f, Drag = 0.5f, Wind = 0.55f, Frame0 = 0, Frame1 = 31, FramePow = 0.62f, Bias = i == 0 ? -0.05f * H : -0.16f * H, Floor = floor }, now + (i == 0 ? 0.03f : 0.16f) * tempo);
                }
                // fire left burning at the foot: it starts with the flash and dies down behind the dirt. Lit later or in front, it reads as a second, smaller explosion.
                var seat = new Vector3(MathF.Cos(heavy), 0, MathF.Sin(heavy)) * (H * Rnd(0, 0.05f));
                for (int i = 0; i < 5; i++)
                {
                    float s = H * Rnd(0.045f, 0.10f), a = Rnd(0, 6.2832f), o = 0.045f * MathF.Sqrt(Rnd(0, 1)); var off = seat + new Vector3(MathF.Cos(a) * o, Rnd(0.02f, 0.055f), MathF.Sin(a) * o) * H;
                    Add(new Particle { Sheet = HasArt ? (i % 2 == 0 ? Sheet.Burst : Sheet.Blaze) : i % 2 == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.5f, 0.95f) * tempo, Size0 = s * 0.7f, Size1 = s * 1.5f, SizePow = 0.5f, Alpha = 0.8f, FadeIn = 0.15f, FadeOut = 0.6f, Gain = FireGain, Tint = new Vector3(1.0f, 0.72f, 0.55f), Tint1 = new Vector3(0.55f, 0.28f, 0.18f), Fades = true, Flip = _r.Next(2) == 0, Rot = Rnd(-0.5f, 0.5f), Pos = pos + off, Vel = off * 0.5f + up * 0.04f * H, Drag = 1, Frame0 = 12, Frame1 = 44, FramePow = 0.8f, Bias = -0.02f * H, Floor = floor }, now + Rnd(0, 0.06f) * tempo);
                }
            }
            // Fire: white-hot for an instant at the root, then a few pockets seen through gaps as they are carried up.
            for (int i = 0; i < 4; i++)
            {
                bool root = i < 2; float s = H * (root ? Rnd(0.13f, 0.18f) : Rnd(0.07f, 0.11f)), a = Rnd(0, 6.2832f), o = root ? 0.05f : 0.06f; var off = new Vector3(MathF.Cos(a) * o, root ? 0.08f : Rnd(0.14f, 0.24f), MathF.Sin(a) * o) * H;
                Add(new Particle { Sheet = HasArt ? Sheet.Burst : _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = (root ? Rnd(0.16f, 0.24f) : Rnd(0.45f, 0.75f)) * tempo, Size0 = s * 0.8f, Size1 = s * (root ? 1.7f : 1.5f), SizePow = 0.4f, Alpha = root ? 1 : 0.6f, FadeIn = root ? 0.01f : 0.05f, FadeOut = 0.6f, Gain = FireGain, Tint = root ? new Vector3(2.6f, 2.2f, 1.8f) : new Vector3(0.60f, 0.40f, 0.30f), Tint1 = new Vector3(0.55f, 0.30f, 0.2f), Fades = HasArt, Lit = !HasArt, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + off, Vel = (off / H + up * 0.25f) * H * (root ? 0.4f : 0.8f), Drag = 2, Frame0 = 4, Frame1 = 44, FramePow = 0.75f, Bias = root ? 0.2f * H : -0.02f * H, Floor = floor }, now + (root ? 0 : Rnd(0, 0.04f)) * tempo);
            }
            // Clods big enough to make out, thrown high: they come out of the cloud late and tumble down through clear air.
            Swarm(pos, H, 85 * detail, black * 1.3f, earth * 0.8f, floor, now);
            int lumps = (int)(26 * detail);
            for (int i = 0; i < lumps; i++)
            {
                float a = _r.Next(3) == 0 ? Rnd(0, 6.2832f) : heavy + Rnd(-1.1f, 1.1f), e = Rnd(0.08f, 0.75f), v = MathF.Sqrt(2 * 9.81f * H * Rnd(0.45f, 1.35f)), s = (0.05f + 0.13f * Rnd(0, 1) * Rnd(0, 1)) * MathF.Sqrt(H / 23f);
                Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(3.2f, 5f) * MathF.Max(0.7f, tempo), Size0 = s, Size1 = s, SizePow = 1, Alpha = 1, FadeOut = 0.1f, Gain = 1, Tint = black * Rnd(1f, 2f), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-7, 7), Frame0 = _r.Next(4), Pos = pos + up * 0.3f, Vel = new Vector3(MathF.Cos(a) * MathF.Sin(e), MathF.Cos(e), MathF.Sin(a) * MathF.Sin(e)) * v, Gravity = 9.81f, Drag = 0.12f, Floor = floor }, now + 0.02f);
            }
            // What hangs afterwards: dark at the foot, brown above, spread as wide as the burst itself and still easing outwards.
            int cloud = Math.Max(6, (int)MathF.Round(Rnd(13, 16) * (HasPlume ? 0.55f : 1) * p.Smoke * few));
            for (int i = 0; i < cloud; i++)
            {
                float q = (i + Rnd(0, 1)) / cloud, a = i * 2.4f + heavy + Rnd(-0.4f, 0.4f), o = MathF.Sqrt(Rnd(0.05f, 1)) * 0.34f, k = Rnd(1.3f, 2.1f) / tempo, s = H * Rnd(0.13f, 0.20f); bool foot = q < 0.35f; var t0 = foot ? black * Rnd(1.2f, 1.8f) : Vector3.Lerp(black * 1.5f, earth, Rnd(0.3f, 0.9f));
                Add(new Particle { Sheet = Sheet.Smoke, Hug = foot, Life = Rnd(6f, 10.5f) * tempo * SmokeLife, Size0 = s * 0.8f, Size1 = s * (foot ? 2.7f : 3.3f), SizePow = 0.5f, Alpha = foot ? 0.52f : 0.38f, FadeIn = 0.09f, FadeOut = 0.85f, Gain = 1, Tint = t0, Tint1 = foot ? earth * Rnd(1.0f, 1.25f) : haze * Rnd(0.85f, 1.1f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.06f, 0.06f), Pos = pos + new Vector3(MathF.Cos(a) * 0.08f, 0.06f, MathF.Sin(a) * 0.08f) * H, Vel = new Vector3(MathF.Cos(a) * o, foot ? 0.03f : 0.06f + 0.52f * (q - 0.35f) / 0.65f, MathF.Sin(a) * o) * H * k, Drag = k * 0.92f, Wind = foot ? 0.6f : 1f, Frame0 = 6, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now + 0.06f * tempo);
            }
            Veil(pos, H, 0.44f, Vector3.Lerp(black * 1.8f, earth, 0.45f), Vector3.Lerp(earth * 1.2f, haze, 0.6f), (HasPlume ? 5 : 9) * MathF.Min(1, few), 7.5f * tempo, 0.45f * tempo, 0.38f, floor, now);
            Blanket(pos, H, 0.55f, haze, Vector3.Lerp(haze, pale, 0.7f), 7 * MathF.Min(1, few), 9f * tempo, 0.5f * tempo, floor, now);
            // now and then a pale puff knocked out to the side, behind the dirt
            for (int i = _r.Next(2); i < 2; i++)
            {
                float a = heavy + 2.4f + i * 0.35f, s = H * Rnd(0.08f, 0.11f); Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(3.5f, 5.5f) * tempo * SmokeLife, Size0 = s * 0.7f, Size1 = s * 2.7f, SizePow = 0.5f, Alpha = 0.36f, FadeIn = 0.14f, FadeOut = 0.86f, Gain = 1, Bias = -0.35f * H, Tint = new Vector3(0.27f, 0.265f, 0.265f), Lit = true, Flip = i == 0, Rot = Rnd(-3, 3), Pos = pos + up * 0.08f * H, Vel = new Vector3(MathF.Cos(a) * 0.45f, 0.30f + 0.12f * i, MathF.Sin(a) * 0.45f) * H * 1.8f / tempo, Drag = 1.8f / tempo, Wind = 1, Frame0 = 6, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now + 0.05f * tempo);
            }
            // pale dust slapped off the ground, low and quickly gone
            int roll = Math.Max(5, (int)(9 * detail));
            for (int i = 0; i < roll; i++)
            {
                float a = (i + Rnd(-0.35f, 0.35f)) / roll * 6.2832f, s = H * Rnd(0.04f, 0.07f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(2.5f, 4f) * tempo * SmokeLife, Size0 = s * 0.6f, Size1 = s * 2.8f, SizePow = 0.5f, Alpha = 0.30f, FadeIn = 0.06f, FadeOut = 0.92f, Gain = 1, Tint = Vector3.Lerp(earth, pale, 0.5f), Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * H * 0.12f + up * s * 0.5f, Vel = d * H * Rnd(0.9f, 1.5f) / tempo, Drag = 2.4f / tempo, Wind = 0.8f, Frame0 = 8, Frame1 = 56, FramePow = 0.6f, Floor = floor }, now);
            }
            // Close-range punch, after Hell Let Loose (j45a7Ny-zhg, 20.2 s) and the game's own explosion_big: a white-hot burst that blows
            // out for a tenth of a second, a low dust wave racing outwards, debris that rains down well away from the crater, and embers.
            if (Oomph)
            {
                Add(new Particle { Sheet = Sheet.Glow, Life = 0.10f, Size0 = R * 0.7f, Size1 = R * 1.3f, SizePow = 0.4f, Alpha = 0.85f, FadeOut = 0.7f, Gain = 5f, Tint = new Vector3(1f, 0.92f, 0.78f), Pos = pos + up * R * 0.4f, Bias = R * 0.8f }, now);
                for (int i = 0; i < 4; i++)
                {
                    float s = R * Rnd(0.55f, 0.85f), a = Rnd(0, 6.2832f); var off = new Vector3(MathF.Cos(a) * 0.35f, Rnd(0.2f, 0.6f), MathF.Sin(a) * 0.35f) * R;
                    Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.08f, 0.11f), Size0 = s * 0.85f, Size1 = s * 1.3f, SizePow = 0.3f, Alpha = 1, FadeOut = 0.35f, Gain = FireGain * 2.4f, Tint = new Vector3(1.25f, 1.1f, 0.85f), Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + off, Vel = off * 3f, Drag = 6, Frame0 = 3, Frame1 = 16, Bias = R * 0.5f, Floor = floor }, now);
                }
                if (_near < 140)
                {
                    // the ground wave: low, fast, and gone in two seconds; it carries about 25 m
                    int ring = Math.Max(8, (int)(14 * few)); var tan = Vector3.Lerp(earth * 1.3f, pale, 0.55f);
                    for (int i = 0; i < ring; i++)
                    {
                        float a = (i + Rnd(-0.3f, 0.3f)) / ring * 6.2832f, s = H * Rnd(0.06f, 0.09f); var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                        Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(1.4f, 2.4f) * SmokeLife, Size0 = s, Size1 = s * 3.2f, SizePow = 0.4f, Alpha = 0.42f, FadeIn = 0.03f, FadeOut = 0.8f, Gain = 1, Tint = tan * Rnd(0.85f, 1.1f), Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.3f, 0.3f), Pos = pos + d * R * 0.4f + up * s * 0.3f, Vel = d * Rnd(10f, 14f), Drag = 0.45f, Wind = 0.4f, Frame0 = 4, Frame1 = 50, FramePow = 0.7f, Floor = floor }, now + 0.03f);
                    }
                }
                if (_near < 55)
                {
                    // debris on high arcs, landing anywhere out to beyond the viewer
                    int rain = (int)(60 * MathF.Min(1, detail + 0.2f));
                    for (int i = 0; i < rain; i++)
                    {
                        float a = Rnd(0, 6.2832f), reach = Rnd(6f, MathF.Max(14f, _near * 1.25f)), e = Rnd(0.9f, 1.3f), v = MathF.Sqrt(9.81f * reach / MathF.Sin(2 * e)), s = Rnd(0.015f, 0.05f) * (_r.Next(8) == 0 ? 1.8f : 1);
                        Add(new Particle { Sheet = Sheet.Clod, Life = 2 * v * MathF.Sin(e) / 9.81f + 0.4f, Size0 = s, Size1 = s, SizePow = 1, Alpha = 1, FadeOut = 0.1f, Gain = 1, Tint = Vector3.Lerp(black * 1.6f, earth, Rnd(0, 1)), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-12, 12), Frame0 = _r.Next(4), Pos = pos + up * 0.5f, Vel = new Vector3(MathF.Cos(a) * MathF.Cos(e), MathF.Sin(e), MathF.Sin(a) * MathF.Cos(e)) * v, Gravity = 9.81f, Drag = 0.03f, Floor = floor }, now + Rnd(0, 0.15f));
                    }
                }
                // embers that hang in the air
                int glows = (int)(18 * detail);
                for (int i = 0; i < glows; i++)
                {
                    float s = Rnd(0.05f, 0.12f); var d = new Vector3(Rnd(-1, 1), Rnd(0.2f, 1), Rnd(-1, 1));
                    Add(new Particle { Sheet = Sheet.Glow, Life = Rnd(3f, 5f), Size0 = s, Size1 = s * 0.6f, SizePow = 1, Alpha = 1, FadeIn = 0.05f, FadeOut = 0.7f, Gain = 3.5f, Tint = new Vector3(1f, 0.55f, 0.2f), Pos = pos + up * R * 0.5f + d * R * 0.4f, Vel = d * Rnd(2f, 6f) + up * Rnd(1f, 3f), Drag = 0.9f, Gravity = 0.5f, Wind = 0.8f }, now + Rnd(0.05f, 0.4f));
                }
            }
        }

        // Water: a standing spout of droplets, foam rings on the surface and a breath of mist. No dust, ever.
        public void Splash(Vector3 pos, float H, float now, float distance)
        {
            if (_ps.Count > 5000) return;
            var n = Vector3.UnitY; float tempo = MathF.Sqrt(H / 1.4f), floor = pos.Y - 0.01f, detail = Density * (distance > 140 ? 0.25f : distance > 60 ? 0.6f : 1f); var white = new Vector3(0.80f, 0.87f, 0.91f); bool big = H > 4;
            for (int i = 0; i < (big ? 3 : 2); i++)
            {
                var dir = Vector3.Normalize(n + new Vector3(Rnd(-0.10f, 0.10f), 0, Rnd(-0.10f, 0.10f))); float s = H * (i == 0 ? 0.56f : Rnd(0.28f, 0.44f));
                Add(new Particle { Sheet = Sheet.Water, Shape = Shape.Jet, Dir = dir, Aspect = Rnd(0.75f, 1.15f) * (big ? 1.5f : 1), Life = 1.25f * tempo * MathF.Sqrt(s / (H * 0.56f)), Size0 = s, Size1 = s * 1.03f, Alpha = 0.95f, FadeOut = 0.25f, Gain = 1, Tint = white, Lit = true, Flip = _r.Next(2) == 0, Pos = pos, Frame1 = 23, FramePow = 0.87f }, now + 0.05f * i * tempo);
            }
            if (H < 7)
            {
                for (int i = 0; i < 2; i++)
                {
                    float s = H * (i == 0 ? 0.50f : 0.27f); var dir = Vector3.Normalize(n + new Vector3(Rnd(-0.08f, 0.08f), 0, Rnd(-0.08f, 0.08f)) * (1 + i * 2));
                    Add(new Particle { Sheet = i == 0 ? Sheet.Jet2 : Sheet.Jet0, Shape = Shape.Jet, Dir = dir, Aspect = i == 0 ? Rnd(0.42f, 0.58f) : Rnd(0.9f, 1.2f), Life = (i == 0 ? 0.75f : 0.55f) * tempo, Size0 = s * 0.85f, Size1 = s, SizePow = 0.5f, Alpha = 0.80f, FadeOut = 0.75f, Gain = 1, Tint = white * 0.95f, Tint1 = white * 1.05f, Fades = true, Lit = true, Flip = _r.Next(2) == 0, Pos = pos, Frame1 = 26, FramePow = 0.75f, Bias = -0.02f }, now);
                }
                // disturbed foam where it went in, and a breath of mist drifting off
                for (int i = 0; i < 3 && distance < 120; i++) { float s = H * Rnd(0.07f, 0.11f); Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(0.7f, 1.2f) * tempo, Size0 = s * 0.6f, Size1 = s * 1.9f, SizePow = 0.5f, Alpha = i == 0 ? 0.5f : 0.26f, FadeIn = 0.06f, FadeOut = 0.9f, Gain = 1, Tint = white, Lit = true, Rot = Rnd(-3, 3), Pos = pos + n * s * (i == 0 ? 0.3f : 1.5f), Vel = n * H * (i == 0 ? 0.05f : Rnd(0.3f, 0.8f)), Drag = 2 / tempo, Wind = 0.5f, Frame0 = 10, Frame1 = 58, FramePow = 0.7f, Floor = floor }, now + 0.03f * i); }
            }
            if (distance < 120) for (int i = 0; i < 2; i++)
                Add(new Particle { Sheet = Sheet.Ring, Shape = Shape.Flat, Dir = n, Life = Rnd(1.3f, 1.8f) * tempo, Size0 = H * 0.05f, Size1 = H * (i == 0 ? 0.62f : 0.40f), SizePow = 0.55f, Alpha = 0.6f, FadeOut = 0.9f, Gain = 1, Tint = white, Lit = true, Rot = Rnd(0, 6), Pos = pos + n * (0.03f + 0.01f * i) }, now + i * 0.22f * tempo);
            int drops = (int)((big ? 26 : 12) * detail);
            for (int i = 0; i < drops; i++)
            {
                float a = Rnd(0, 6.2832f), q = Rnd(0.05f, 0.6f);
                Add(new Particle { Sheet = Sheet.Glow, Life = 1.6f * tempo, Size0 = Rnd(0.010f, 0.026f) * tempo, Size1 = 0.01f * tempo, Alpha = 0.9f, FadeOut = 0.2f, Gain = 1.1f, Tint = white, Lit = true, Pos = pos + n * 0.03f, Vel = Vector3.Normalize(new Vector3(MathF.Cos(a) * q, 1, MathF.Sin(a) * q)) * MathF.Sqrt(2 * 9.81f * H * Rnd(0.15f, 0.9f)), Gravity = 9.81f, Drag = 0.2f, Floor = floor }, now);
            }
            for (int i = 0; i < (big ? 6 : 1); i++)
            {
                float s = H * (big ? Rnd(0.10f, 0.18f) : 0.10f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(0.8f, 1.5f) * tempo, Size0 = s * 0.6f, Size1 = s * 2.2f, SizePow = 0.5f, Alpha = big ? 0.32f : 0.13f, FadeIn = 0.08f, FadeOut = 0.9f, Gain = 1, Tint = white, Lit = true, Rot = Rnd(-3, 3), Pos = pos + n * s * 0.5f, Vel = new Vector3(Rnd(-0.15f, 0.15f), big ? Rnd(0.1f, 0.9f) : 0.4f, Rnd(-0.15f, 0.15f)) * H * 2 / tempo, Drag = 2 / tempo, Wind = 0.4f, Frame0 = 14, Frame1 = 60, FramePow = 0.7f, Floor = floor }, now);
            }
        }

        // Powder lying on a surface: a few soft uneven patches on top of each other.
        void Smudge(Vector3 pos, Vector3 n, float size, float alpha, float life, Vector3 tint, float now)
        {
            var a = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var b = Vector3.Cross(n, a);
            for (int i = 0; i < 3; i++) { float s = size * (i == 0 ? 1 : Rnd(0.45f, 0.75f)); Add(new Particle { Sheet = Sheet.Smoke, Shape = Shape.Flat, Dir = n, Life = life * Rnd(0.85f, 1.1f), Size0 = s * 0.45f, Size1 = s, SizePow = 0.22f, Alpha = alpha * Rnd(0.6f, 0.9f), FadeOut = 0.85f, Gain = 1, Tint = tint * Rnd(0.92f, 1.05f), Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(0, 6), Pos = pos + n * (0.02f + 0.006f * i) + (i == 0 ? Vector3.Zero : (a * Rnd(-1, 1) + b * Rnd(-1, 1)) * size * 0.55f), Frame0 = Rnd(16, 26), Frame1 = Rnd(36, 46) }, now); }
        }

        // Bullet strike on a surface facing 'n'.
        public void Hit(Strike k, Surface on, Vector3 pos, Vector3 n, Vector3 soil, float now, float distance, float sizeMul)
        {
            while (_hits.Count > 0 && now - _hits.Peek() > 1f) _hits.Dequeue();
            float load = Math.Clamp(1.6f - _hits.Count / 45f, 0.25f, 1f); _hits.Enqueue(now);
            if (_ps.Count > 5000) return; // keep room for explosions
            if (on == Surface.Flesh) { Body(k, pos, n, now, distance, sizeMul, load * Density); return; }
            if (on == Surface.Water) { Splash(pos, k.Height * sizeMul * Rnd(0.7f, 1.35f), now, distance); return; }
            float detail = load * Density * (distance > 140 ? 0.25f : distance > 60 ? 0.6f : 1f);
            float H = k.Height * sizeMul * (0.55f + 1.0f * MathF.Pow(Rnd(0, 1), 1.5f)) * (on == Surface.Soil ? 1.15f : 1f), tempo = MathF.Sqrt(H / 1.5f);
            int mood = _r.Next(100); bool snap = mood < 38, kick = mood >= 72 && mood < 92; if (snap) { H *= on == Surface.Soil ? 0.62f : 0.78f; tempo *= 0.62f; } else if (kick) { H *= 0.85f; tempo *= 0.85f; } else if (mood >= 92) { H *= 1.35f; tempo *= 1.15f; }
            bool wood = on == Surface.Wood; if (wood) { H *= 1.05f; tempo *= 0.95f; }
            var side = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var other = Vector3.Cross(n, side);
            var dust = on switch { Surface.Soil => Vector3.Lerp(soil * 1.5f, new Vector3(0.62f, 0.52f, 0.40f), 0.65f), Surface.Wood => new Vector3(0.40f, 0.30f, 0.20f), Surface.Metal => new Vector3(0.30f, 0.30f, 0.30f), Surface.Water => new Vector3(0.80f, 0.86f, 0.90f), _ => new Vector3(0.60f, 0.57f, 0.53f) };
            var dir = Vector3.Normalize(n + side * Rnd(-0.20f, 0.20f) + other * Rnd(-0.20f, 0.20f)); if (kick) { float a = Rnd(0, 6.2832f), q = Rnd(1.3f, 2.4f); dir = Vector3.Normalize(n + (side * MathF.Cos(a) + other * MathF.Sin(a)) * q); } int pick = _r.Next(10), shape = snap ? 2 : pick < 4 ? 0 : pick < 7 ? 1 : 2; dust *= Rnd(0.72f, 0.96f);
            bool flat = n.Y > 0.6f; float floor = flat ? pos.Y - 0.02f : float.MinValue; Vector3 Cone(float spread) { float a = Rnd(0, 6.2832f), q = spread * MathF.Sqrt(Rnd(0, 1)); return Vector3.Normalize(n + (side * MathF.Cos(a) + other * MathF.Sin(a)) * q); }
            bool metal = on == Surface.Metal;

            // The powder jet
            if (!metal) Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + shape), Shape = Shape.Jet, Dir = dir, Aspect = Rnd(0.8f, 1.3f), Life = 1.35f * tempo * Rnd(0.85f, 1.2f), Size0 = H * (shape == 2 ? 0.50f : 0.54f), Size1 = H * 0.62f, SizePow = 0.6f, Alpha = Rnd(0.82f, 0.97f) * (wood ? 0.92f : 1), FadeOut = 0.55f, Gain = 1, Tint = dust * 1.05f, Tint1 = dust * 1.2f, Fades = true, Lit = true, Flip = _r.Next(2) == 0, Pos = pos, Wind = 0.15f, Frame1 = 31, FramePow = 0.833f }, now);
            if (distance > 260) return; // a distant puff needs nothing more
            // Sometimes a second, smaller kick from the same hole
            if (!metal && detail > 0.5f && _r.Next(3) == 0) Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + _r.Next(3)), Shape = Shape.Jet, Dir = Vector3.Normalize(n + side * Rnd(-0.6f, 0.6f) + other * Rnd(-0.6f, 0.6f)), Aspect = Rnd(0.8f, 1.2f), Life = 1.0f * tempo, Size0 = H * 0.28f, Size1 = H * 0.34f, SizePow = 0.6f, Alpha = 0.85f, FadeOut = 0.4f, Gain = 1, Tint = dust, Lit = true, Flip = _r.Next(2) == 0, Pos = pos, Wind = 0.15f, Frame1 = 31, FramePow = 0.833f }, now + Rnd(0.01f, 0.06f));
            // Haze peeling away to one side, which also gives body to hits on walls facing the player
            int haze = metal ? 1 : Math.Max(1, (int)MathF.Round((snap || wood ? 2 : 4) * detail));
            for (int i = 0; i < haze; i++)
            {
                float h = (i + Rnd(0.2f, 1f)) / haze, s = H * (0.09f + 0.10f * h) * Rnd(0.8f, 1.25f), kd = 4.5f / tempo;
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(1.5f, 2.9f) * tempo * SmokeLife, Size0 = s * 0.5f, Size1 = s * 2.6f, SizePow = 0.5f, Alpha = metal ? 0.32f : on == Surface.Water ? 0.18f : 0.34f, FadeIn = 0.06f, FadeOut = 0.9f, Gain = 1, Tint = dust, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.2f, 0.2f), Pos = pos + n * s * 0.5f, Vel = (dir * (0.15f + 0.75f * h) + side * Rnd(-0.08f, 0.08f)) * H * kd, Drag = kd, Wind = 0.35f + 0.5f * h, Frame0 = 10, Frame1 = 58, FramePow = 0.7f, Floor = floor }, now);
            }
            // Dust that stays at the hole and thins out from there, so the puff never looks cut loose
            int root = metal || distance > 160 ? 0 : snap && !(on == Surface.Masonry) ? 2 : Math.Max(1, (int)MathF.Round((on == Surface.Masonry ? 5 : 3) * detail));
            for (int i = 0; i < root; i++)
            {
                float s = H * Rnd(0.085f, 0.135f), kd = 2.4f / tempo;
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(1.5f, 2.4f) * tempo * SmokeLife, Size0 = s * 0.6f, Size1 = s * 2.0f, SizePow = 0.5f, Alpha = 0.62f, FadeIn = 0.10f, FadeOut = 0.85f, Gain = 1, Tint = dust, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.2f, 0.2f), Pos = pos + n * s * 0.5f + (side * Rnd(-0.05f, 0.05f) + other * Rnd(-0.05f, 0.05f)) * H, Vel = (dir * (0.05f + 0.06f * i) + (side * Rnd(-1, 1) + other * Rnd(-1, 1)) * (on == Surface.Masonry ? 0.14f : 0.07f)) * H * kd, Drag = kd, Wind = 0.12f, Frame0 = 8, Frame1 = 56, FramePow = 0.7f, Floor = floor }, now + 0.02f);
            }
            // Powder sprayed flat over the surface
            if (!metal && distance < 70 && load > 0.5f)
                Smudge(pos, n, H * (on == Surface.Masonry ? 0.34f : 0.24f), wood ? 0.7f : 0.95f, Rnd(1.3f, 2.1f) * MathF.Sqrt(MathF.Max(0.6f, tempo)), dust * 1.05f, now);
            // Pebbles, splinters or drops thrown off the tip
            int bits = (int)MathF.Round((metal ? 0 : wood ? 3 : 11) * detail * MathF.Min(2f, tempo));
            for (int i = 0; i < bits; i++)
            {
                float reach = H * Rnd(0.35f, 1.35f), s = Rnd(0.007f, 0.024f) * MathF.Sqrt(H / 1.5f) * (_r.Next(6) == 0 ? 1.8f : 1);
                Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(0.8f, 1.6f) * tempo, Size0 = s, Size1 = s, SizePow = 1, Alpha = 1, FadeOut = 0.2f, Gain = 1, Tint = Vector3.Lerp(on == Surface.Soil ? soil : dust * 0.7f, dust * 1.25f, Rnd(0, 1)), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-14, 14), Frame0 = _r.Next(4), Pos = pos + n * 0.03f, Vel = Cone(0.32f) * MathF.Sqrt(2 * 9.81f * reach) * 1.08f, Gravity = 9.81f, Drag = 0.3f, Floor = floor }, now);
            }
            // Chips flung wide and fast, pale and dark mixed, after Project Reality (8fc1NEvLAnE, 585.9 s): what makes a hit on a wall read close up.
            int splinters = !wood || distance > 60 ? 0 : (int)MathF.Round(Rnd(16, 26) * detail);
            for (int i = 0; i < splinters; i++)
            {
                // drawn stretched along their flight: the faster, the longer
                float s = Rnd(0.006f, 0.013f), pale = Rnd(0, 1); Add(new Particle { Sheet = Sheet.Clod, Shape = Shape.Spark, Life = Rnd(0.5f, 1.0f), Size0 = s, Size1 = s, Alpha = 1, FadeOut = 0.2f, Gain = 1, Tint = Vector3.Lerp(new Vector3(0.30f, 0.20f, 0.11f), new Vector3(0.95f, 0.76f, 0.50f), MathF.Sqrt(pale)), Lit = true, Frame0 = _r.Next(4), Pos = pos + n * 0.03f, Vel = Cone(0.9f) * Rnd(4f, 13f), Gravity = 9.81f, Drag = 0.5f, Floor = floor }, now + Rnd(0, 0.015f));
            }
            int flung = metal || wood || distance > 45 ? 0 : (int)MathF.Round((on == Surface.Soil ? 6 : 12) * detail);
            for (int i = 0; i < flung; i++)
            {
                float s = Rnd(0.012f, 0.032f) * (_r.Next(5) == 0 ? 2.0f : 1); bool pale = _r.Next(10) < (on == Surface.Masonry ? 6 : 3);
                Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(0.5f, 1.1f), Size0 = s, Size1 = s, SizePow = 1, Alpha = 1, FadeOut = 0.2f, Gain = 1, Tint = pale ? dust * Rnd(1.1f, 1.45f) : dust * Rnd(0.18f, 0.35f), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-20, 20), Frame0 = _r.Next(4), Pos = pos + n * 0.03f, Vel = Cone(1.0f) * Rnd(4f, 13f), Gravity = 9.81f, Drag = 0.6f, Floor = floor }, now + Rnd(0, 0.02f));
            }
            // Sparks: plenty on metal, very rarely on stone. Roads and other non-terrain ground count as stone too.
            int sparks = metal ? Math.Max(3, (int)(16 * detail)) : on == Surface.Masonry && distance < 40 && _r.Next(14) == 0 ? 2 : 0;
            for (int i = 0; i < sparks; i++)
                Ember(pos + n * 0.02f, Cone(1.1f) * Rnd(3f, 13f), Rnd(0.12f, 0.5f), 0.55f, Rnd(1.5f, 3f), 0, floor, now);
            if (metal) Add(new Particle { Sheet = Sheet.Glow, Life = 0.06f, Size0 = 0.10f * sizeMul, Size1 = 0.22f * sizeMul, SizePow = 0.5f, Alpha = 0.9f, FadeOut = 1, Gain = 4, Tint = new Vector3(1f, 0.8f, 0.5f), Pos = pos + n * 0.04f, Bias = 0.1f }, now);
        }

        // Shell against armour, after the tank fight in Fury: a white flash, a fountain of fine sparks off the plate, a lick of flame,
        // sparks dribbling down and a little blue-grey smoke. Never earth or dust. power: 1 = tank gun, less for autocannons.
        public void Armour(Vector3 pos, Vector3 n, float power, float floor, float now, float distance, Anchor anchor = null)
        {
            int before = _ps.Count; if (before > 5000) return;
            while (_hits.Count > 0 && now - _hits.Peek() > 1f) _hits.Dequeue(); float load = Math.Clamp(1.4f - _hits.Count / 40f, 0.3f, 1f); _hits.Enqueue(now);
            float detail = load * Density * (distance > 220 ? 0.3f : distance > 110 ? 0.6f : 1f), R = 1.2f * power * SizeMul * Rnd(0.85f, 1.2f), v = MathF.Sqrt(power);
            var side = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var other = Vector3.Cross(n, side); var up = Vector3.UnitY;
            float turn = Rnd(0, 6.2832f); var skid = side * MathF.Cos(turn) + other * MathF.Sin(turn); // the way the shot glances off
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.12f, Size0 = R * 0.75f, Size1 = R * 1.5f, SizePow = 0.4f, Alpha = 1f, FadeOut = 0.8f, Gain = 8f, Tint = new Vector3(1f, 0.90f, 0.70f), Pos = pos + n * R * 0.12f, Bias = R * 0.6f }, now);
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.28f, Size0 = R * 1.3f, Size1 = R * 2.2f, SizePow = 0.5f, Alpha = 0.34f, FadeOut = 1, Gain = 2f, Tint = new Vector3(1f, 0.58f, 0.24f), Pos = pos + n * R * 0.15f, Bias = R * 0.6f }, now);
            // a tight white core: small cards stay crisp against the plate, where one big card would fade out
            for (int i = 0; i < 4; i++) { float s = MathF.Min(0.44f, R * 0.36f) * Rnd(0.8f, 1f); Add(new Particle { Sheet = Sheet.Glow, Life = Rnd(0.07f, 0.095f), Size0 = s * 0.8f, Size1 = s, Alpha = 1, FadeOut = 0.5f, Gain = 8f, Tint = new Vector3(1f, 0.92f, 0.74f), Pos = pos + n * (0.10f + 0.12f * i) * power + (side * Rnd(-0.06f, 0.06f) + other * Rnd(-0.06f, 0.06f)) * R, Bias = R * 0.6f }, now); }
            // the fountain: most of it fans out flat along the plate, the rest straight back
            int sparks = Math.Max(6, (int)(520 * MathF.Min(1.2f, power) * detail));
            for (int i = 0; i < sparks; i++)
            {
                float a = Rnd(0, 6.2832f), e = 0.10f + 1.35f * MathF.Pow(Rnd(0, 1), 1.3f); var d = n * MathF.Sin(e) + (side * MathF.Cos(a) + other * MathF.Sin(a)) * MathF.Cos(e);
                if (_r.Next(5) < 2) d = Vector3.Normalize(d + skid * 0.8f);
                Ember(pos + n * 0.03f, d * (1.5f + 30f * MathF.Pow(Rnd(0, 1), 1.9f)) * v, Rnd(0.25f, 1.05f), 1.35f, Rnd(1.8f, 3.8f), 0.05f, floor, now + Rnd(0, 0.025f));
            }
            if (distance < 160)
            {
                // molten bits that keep dripping from the hole
                int drips = (int)(110 * power * detail);
                for (int i = 0; i < drips; i++) { float q = Rnd(0, 1); Ember(pos + n * 0.04f, Vector3.Normalize(n + side * Rnd(-0.8f, 0.8f) + other * Rnd(-0.8f, 0.8f)) * Rnd(0.6f, 3.6f) * (1.1f - q), Rnd(0.5f, 1.1f), 1.0f, 0.5f, 0.05f, floor, now + 0.04f + 0.95f * q * q); }
                int chips = (int)(9 * power * detail);
                for (int i = 0; i < chips; i++) { float s = Rnd(0.008f, 0.026f); Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(0.7f, 1.4f), Size0 = s, Size1 = s, Alpha = 1, FadeOut = 0.2f, Gain = 1, Tint = new Vector3(Rnd(0.04f, 0.10f)), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-18, 18), Frame0 = _r.Next(4), Pos = pos + n * 0.04f, Vel = Vector3.Normalize(n + side * Rnd(-0.9f, 0.9f) + other * Rnd(-0.9f, 0.9f) + up * 0.3f) * Rnd(3f, 11f) * v, Gravity = 9.81f, Drag = 0.3f, Floor = floor }, now); }
            }
            // a lick of flame spat back out
            int licks = power < 0.7f ? 0 : _r.Next(0, 3);
            for (int i = 0; i < licks; i++)
            {
                float s = R * Rnd(0.20f, 0.34f); var d = Vector3.Normalize(n + side * Rnd(-0.5f, 0.5f) + other * Rnd(-0.5f, 0.5f));
                Add(new Particle { Sheet = HasArt ? Sheet.Burst : _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.16f, 0.30f), Size0 = s * 0.6f, Size1 = s * 1.4f, SizePow = 0.4f, Alpha = 1, FadeOut = 0.6f, Gain = FireGain * 1.2f, Tint = HasArt ? new Vector3(1.05f, 0.80f, 0.70f) : Vector3.One, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * s * 0.5f, Vel = d * Rnd(2f, 5f), Drag = 4, Frame0 = 4, Frame1 = 42, FramePow = 0.8f, Bias = 0.1f }, now + 0.02f);
            }
            // thin gun-metal smoke, pushed off the plate and then rising
            int puffs = distance > 260 ? 1 : Math.Max(2, (int)MathF.Round(10 * MathF.Min(1, power) * MathF.Min(1, detail + 0.2f)));
            for (int i = 0; i < puffs; i++)
            {
                float s = R * Rnd(0.18f, 0.32f), k = Rnd(0.75f, 1.25f); var t0 = new Vector3(0.115f, 0.125f, 0.145f) * k; var d = Vector3.Normalize(n + side * Rnd(-0.8f, 0.8f) + other * Rnd(-0.8f, 0.8f));
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(1.3f, 2.8f) * SmokeLife, Size0 = s * 0.6f, Size1 = s * 3.2f, SizePow = 0.5f, Alpha = 0.50f, FadeIn = 0.05f, FadeOut = 0.92f, Gain = 1, Tint = t0, Tint1 = t0 * 1.7f, Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.2f, 0.2f), Pos = pos + n * s * 0.7f, Vel = d * R * Rnd(0.8f, 2.4f) + up * Rnd(0.3f, 0.9f), Drag = 2.4f, Wind = 0.8f, Frame0 = 8, Frame1 = 57, FramePow = 0.65f }, now + 0.03f + Rnd(0, 0.15f));
            }
            if (anchor != null) for (int i = before; i < _ps.Count; i++) { var q = _ps[i]; q.Anchor = anchor; _ps[i] = q; }
        }

        // High explosive against armour, after "1944 The Final Defence" (StuG hit at 339.6 s): a hard white flash on the plate, a short
        // fireball swallowed at once by smoke, a spray of dark and pale fragments with a few sparks, then pale grey smoke that wraps
        // the hull and rises as a soft column for several seconds. Never earth. power: 1 = tank HE (75 mm), 2.2 = 105 mm and up, which also
        // raises the artillery plume, in soot or grey (brown would read as earth).
        // The game's shockwave only bends the solid scene behind it, so any dust in front of its edge hides it. For its third of a second,
        // everything beyond the fireball (dust, smoke, dirt jets, plumes, stray flame) is held thin, then comes back in. Sparks and clods are too small to matter.
        const float HoldTail = 0.22f; public static bool Gap = true; public static float GapFloor = 0.25f; // GapFloor: how much of a held card still shows (1 = as before)
        void Clearing(int before, Vector3 at, float core, float bubble, float now)
        {
            if (!Gap || GapFloor >= 1) return; float r = MathF.Max(core, bubble * 0.35f); if (r >= bubble) return;
            for (int i = before; i < _ps.Count; i++) { var q = _ps[i]; if (q.Sheet is Sheet.Spark or Sheet.Clod) continue; q.Gap = at; q.GapR = r; q.GapUntil = now + 0.38f; _ps[i] = q; }
        }
        public void Smash(Vector3 pos, Vector3 n, float power, float floor, float now, float distance, Anchor anchor = null)
        {
            int before = _ps.Count; if (before > 5000) return;
            while (_hits.Count > 0 && now - _hits.Peek() > 1f) _hits.Dequeue(); float load = Math.Clamp(1.4f - _hits.Count / 40f, 0.3f, 1f); _hits.Enqueue(now);
            float detail = load * Density * (distance > 220 ? 0.3f : distance > 110 ? 0.6f : 1f), R = 1.5f * power * SizeMul * Rnd(0.85f, 1.15f), v = MathF.Sqrt(power);
            var side = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var other = Vector3.Cross(n, side); var up = Vector3.UnitY;
            Vector3 Out(float spread, float lift) => Vector3.Normalize(n + side * Rnd(-spread, spread) + other * Rnd(-spread, spread) + up * lift);
            // flash: one or two frames, white-yellow, tight on the plate
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.10f, Size0 = R * 1.0f, Size1 = R * 1.8f, SizePow = 0.4f, Alpha = 1f, FadeOut = 0.8f, Gain = 8f, Tint = new Vector3(1f, 0.88f, 0.62f), Pos = pos + n * R * 0.15f, Bias = R * 0.6f }, now);
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.35f, Size0 = R * 1.6f, Size1 = R * 2.6f, SizePow = 0.5f, Alpha = 0.40f, FadeOut = 1, Gain = 2.2f, Tint = new Vector3(1f, 0.55f, 0.22f), Pos = pos + n * R * 0.25f, Bias = R * 0.6f }, now);
            for (int i = 0; i < 5; i++) { float s = MathF.Min(0.44f, R * 0.30f) * Rnd(0.8f, 1f); Add(new Particle { Sheet = Sheet.Glow, Life = Rnd(0.06f, 0.09f), Size0 = s * 0.8f, Size1 = s, Alpha = 1, FadeOut = 0.5f, Gain = 8f, Tint = new Vector3(1f, 0.92f, 0.74f), Pos = pos + n * (0.10f + 0.13f * i) * power + (side * Rnd(-0.08f, 0.08f) + other * Rnd(-0.08f, 0.08f)) * R, Bias = R * 0.6f }, now); }
            // fireball: a few fast lobes thrown off the plate, gone in a third of a second
            int lobes = _r.Next(3, 5);
            for (int i = 0; i < lobes; i++)
            {
                float s = R * (i == 0 ? Rnd(0.75f, 0.95f) : Rnd(0.45f, 0.7f)); var d = Out(0.7f, 0.25f);
                Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.26f, 0.42f), Size0 = s * 0.45f, Size1 = s * 1.25f, SizePow = 0.35f, Alpha = 1, FadeIn = 0.004f, FadeOut = 0.7f, Gain = FireGain * 1.15f, Tint = Vector3.One, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * s * 0.35f, Vel = d * R * Rnd(2.0f, 4.0f), Drag = 4.5f, Frame0 = 3, Frame1 = 30, FramePow = 0.75f, Bias = R * 0.3f, Floor = floor }, now + Rnd(0, 0.03f));
            }
            // fragments: more debris than sparks, dark steel and pale paint and concrete-like flecks, a few big pieces
            if (distance < 200)
            {
                int bits = (int)(110 * MathF.Min(power, 1.8f) * detail);
                for (int i = 0; i < bits; i++)
                {
                    bool big = i < 8, pale = !big && _r.Next(5) < 2; float s = big ? Rnd(0.05f, 0.10f) : Rnd(0.010f, 0.035f);
                    Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(0.9f, 1.8f), Size0 = s, Size1 = s, Alpha = 1, FadeOut = 0.2f, Gain = 1, Tint = pale ? new Vector3(Rnd(0.35f, 0.55f)) : new Vector3(Rnd(0.03f, 0.09f)), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-16, 16), Frame0 = _r.Next(4), Pos = pos + n * 0.05f, Vel = Out(1.1f, Rnd(0.2f, 0.9f)) * Rnd(3f, big ? 8f : 17f) * v, Gravity = 9.81f, Drag = big ? 0.15f : 0.35f, Floor = floor }, now + Rnd(0, 0.04f));
                }
            }
            int sparks = Math.Max(4, (int)(170 * MathF.Min(power, 1.5f) * detail));
            for (int i = 0; i < sparks; i++)
            {
                float a = Rnd(0, 6.2832f), e = 0.15f + 1.3f * MathF.Pow(Rnd(0, 1), 1.2f); var d = n * MathF.Sin(e) + (side * MathF.Cos(a) + other * MathF.Sin(a)) * MathF.Cos(e);
                Ember(pos + n * 0.05f, d * (2f + 24f * MathF.Pow(Rnd(0, 1), 1.8f)) * v, Rnd(0.2f, 0.8f), 1.2f, Rnd(1.8f, 3.5f), 0.05f, floor, now + Rnd(0, 0.03f));
            }
            // pale grey smoke: a fast burst that wraps the plate, then a soft column that keeps rising
            var grey = new Vector3(0.40f, 0.41f, 0.43f);
            int burst = distance > 260 ? 2 : Math.Max(3, (int)MathF.Round(13 * MathF.Min(1, detail + 0.2f)));
            for (int i = 0; i < burst; i++)
            {
                float s = R * Rnd(0.40f, 0.62f), k = Rnd(0.85f, 1.12f); var d = Out(1.6f, 0.2f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(3.8f, 5.6f) * SmokeLife, Size0 = s * 0.5f, Size1 = s * 4.4f, SizePow = 0.4f, Alpha = 0.78f, FadeIn = 0.02f, FadeOut = 0.85f, Gain = 1, Tint = grey * k * 0.85f, Tint1 = grey * k, Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.25f, 0.25f), Pos = pos + n * s * 0.5f, Vel = d * R * Rnd(2.0f, 4.0f) + up * Rnd(0.3f, 0.8f), Drag = 2.4f, Wind = 0.8f, Frame0 = 6, Frame1 = 57, FramePow = 0.6f }, now + 0.04f + Rnd(0, 0.10f));
            }
            if (power >= 1.5f && HasPlume)
            {
                bool soot = _r.Next(2) == 0; var c0 = (soot ? new Vector3(0.035f, 0.034f, 0.035f) : new Vector3(0.20f, 0.20f, 0.21f)) * Rnd(0.85f, 1.15f); var c1 = soot ? new Vector3(0.12f, 0.12f, 0.125f) : grey * 0.9f;
                float h = 8.5f * power * SizeMul * Rnd(0.85f, 1.15f), tempo = MathF.Sqrt(power);
                Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Plume0 : Sheet.Plume1, Shape = Shape.Upright, Aspect = 2 / Rnd(0.95f, 1.15f), Rot = Rnd(-0.14f, 0.14f), Life = Rnd(6.5f, 8.5f) * tempo * SmokeLife, Size0 = h * 0.05f, Size1 = h * 0.30f, SizePow = 0.28f, Alpha = 1f, FadeIn = 0.004f, FadeOut = 0.66f, Gain = 1, Tint = c0, Tint1 = c1, Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                    Pos = pos + n * R * 0.3f - up * R * 0.2f, Vel = n * R * 0.1f, Drag = 0.5f, Wind = 0.55f, Frame0 = 0, Frame1 = 27.5f, FramePow = 0.75f, Bias = R * 0.4f, Floor = floor }, now + 0.03f);
            }
            int column = distance > 260 ? 1 : Math.Max(2, (int)MathF.Round(5 * MathF.Min(1, detail + 0.3f)));
            for (int i = 0; i < column; i++)
            {
                float s = R * Rnd(0.55f, 0.85f), k = Rnd(0.9f, 1.1f), q = i / (float)column;
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(6.5f, 8.5f) * SmokeLife, Size0 = s * 0.8f, Size1 = s * 3.8f, SizePow = 0.5f, Alpha = 0.62f, FadeIn = 0.12f, FadeOut = 0.75f, Gain = 1, Tint = grey * k, Tint1 = grey * k * 1.08f, Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.1f, 0.1f), Pos = pos + n * R * 0.5f + up * R * 0.3f * q + side * R * Rnd(-0.3f, 0.3f), Vel = n * R * 0.4f + up * Rnd(0.9f, 1.6f) * (1 + q), Drag = 0.9f, Wind = 1f, Frame0 = 10, Frame1 = 60, FramePow = 0.7f }, now + 0.15f + 0.6f * q * Rnd(0.8f, 1.2f));
            }
            Clearing(before, pos, R, power > 2.5f ? 20f : 12.5f, now);
            if (anchor != null) for (int i = before; i < _ps.Count; i++) { var q = _ps[i]; q.Anchor = anchor; _ps[i] = q; }
        }

        // Shell into a building: the wall itself goes up. The blast is thrown out along the wall's normal 'n' as pale plaster and stone dust with a dark
        // heart, rubble tumbles down the face, a curtain of dust slides after it and rolls out where it lands, and a pale cloud is left hanging. Never earth.
        // floor: height of the ground under the wall.
        public void Breach(Profile p, Vector3 pos, Vector3 n, float floor, float now, float distance)
        {
            int before = _ps.Count; if (before > 6500) return;
            while (_recent.Count > 0 && now - _recent.Peek() > 6f) _recent.Dequeue(); float load = Math.Clamp(1.5f - _recent.Count / (float)Math.Max(1, MaxBlasts), 0.3f, 1f); _recent.Enqueue(now);
            float detail = load * Density * (distance > 220 ? 0.35f : distance > 110 ? 0.65f : 1f), few = MathF.Min(1, detail + 0.3f);
            // H: how far the dust is thrown. A wall gives less loose material than earth, so big shells grow less than they do on open ground.
            float H = 2.9f * MathF.Pow(MathF.Max(1.5f, p.Column), 0.52f) * SizeMul * Rnd(0.9f, 1.12f), R = MathF.Min(p.Radius, H * 0.38f / SizeMul) * SizeMul, tempo = MathF.Sqrt(H / 7f) * Rnd(0.94f, 1.1f), v = MathF.Sqrt(H / 7f), drop = Math.Clamp(pos.Y - floor, 0, 40);
            var up = Vector3.UnitY; var side = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? up : Vector3.UnitX)); var other = Vector3.Cross(n, side);
            Vector3 Out(float spread, float lift = 0) { float a = Rnd(0, 6.2832f), q = spread * MathF.Sqrt(Rnd(0, 1)); return Vector3.Normalize(n + (side * MathF.Cos(a) + other * MathF.Sin(a)) * q + up * lift); }
            // what the wall is made of varies: grey stone, warm plaster, now and then a breath of brick
            int stuff = _r.Next(5); var stone = (stuff < 2 ? new Vector3(0.66f, 0.645f, 0.615f) : stuff < 4 ? new Vector3(0.70f, 0.64f, 0.555f) : new Vector3(0.62f, 0.52f, 0.44f)) * Rnd(0.88f, 1.08f); var soot = new Vector3(0.075f, 0.070f, 0.066f);

            // flash and a short fireball, swallowed by the dust
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.10f, Size0 = R * 0.7f, Size1 = R * 1.35f, SizePow = 0.4f, Alpha = 1f, FadeOut = 0.8f, Gain = 6f, Tint = new Vector3(1f, 0.86f, 0.60f), Pos = pos + n * R * 0.3f, Bias = R }, now);
            Add(new Particle { Sheet = Sheet.Glow, Life = 0.32f, Size0 = R * 1.5f, Size1 = R * 2.4f, SizePow = 0.5f, Alpha = 0.35f, FadeOut = 1, Gain = 2f, Tint = new Vector3(1f, 0.52f, 0.20f), Pos = pos + n * R * 0.4f, Bias = R }, now);
            int lobes = p.Column < 4 ? 1 : _r.Next(3, 5);
            for (int i = 0; i < lobes; i++)
            {
                float s = R * (i == 0 ? Rnd(0.60f, 0.78f) : Rnd(0.36f, 0.56f)); var d = Out(0.8f, 0.15f);
                Add(new Particle { Sheet = _r.Next(2) == 0 ? Sheet.Fire : Sheet.Fire1, Life = Rnd(0.24f, 0.40f) * MathF.Sqrt(v), Size0 = s * 0.45f, Size1 = s * 1.2f, SizePow = 0.35f, Alpha = 1, FadeIn = 0.004f, FadeOut = 0.7f, Gain = FireGain * 1.15f, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = pos + d * s * 0.45f, Vel = d * R * Rnd(1.8f, 3.6f), Drag = 4.5f, Frame0 = 3, Frame1 = 30, FramePow = 0.75f, Bias = R * 0.35f }, now + Rnd(0, 0.03f));
            }
            // jets of broken wall fanning out: thick ones first, slim fast ones between them
            int jets = Math.Max(4, (int)MathF.Round(9 * few)); float turn = Rnd(0, 6.2832f);
            for (int i = 0; i < jets; i++)
            {
                bool slim = i % 3 == 2; float a = turn + (i + Rnd(-0.3f, 0.3f)) / jets * 6.2832f, e = i == 0 ? 0.12f : Rnd(0.35f, 1.0f), h = H * (slim ? Rnd(0.75f, 1.05f) : Rnd(0.52f, 0.80f)) * (1 - 0.28f * e), tone = Rnd(0.85f, 1.12f);
                var d = Vector3.Normalize(n * MathF.Cos(e) + (side * MathF.Cos(a) + other * MathF.Sin(a)) * MathF.Sin(e)); var t0 = Vector3.Lerp(stone, soot, slim ? 0.05f : Rnd(0.10f, 0.45f)) * tone;
                Add(new Particle { Sheet = slim ? (Sheet)((int)Sheet.Jet0 + _r.Next(3)) : i % 3 == 0 ? Of(Sheet.Mortar, Sheet.Mortar1, _r.Next(3)) : (Sheet)((int)Sheet.Grenade0 + _r.Next(3)), Shape = Shape.Jet, Dir = d, Aspect = slim ? Rnd(0.7f, 1.0f) : Rnd(1.1f, 1.6f), Life = (slim ? 1.3f : 2.1f) * tempo * Rnd(0.85f, 1.15f), Size0 = h * 0.50f, Size1 = h * 0.66f, SizePow = 0.5f, Alpha = 0.95f, FadeOut = 0.72f, Topple = 0.35f, Gain = 1, Tint = t0, Tint1 = Vector3.Lerp(t0, stone, 0.75f), Fades = true, Lit = true, Flip = _r.Next(2) == 0,
                    Pos = pos + n * 0.05f, Wind = 0.12f, Frame1 = slim ? 31 : 42, FramePow = slim ? 0.8333f : 0.52f }, now + Rnd(0, 0.04f));
            }
            // the cloud: bursts out in every direction off the wall, so it also has body when seen face on. Dark in the middle for a moment, then stone.
            int burst = distance > 300 ? 6 : Math.Max(7, (int)MathF.Round(22 * few));
            for (int i = 0; i < burst; i++)
            {
                float q = (i + Rnd(0, 1)) / burst, s = H * Rnd(0.10f, 0.165f), k = Rnd(2.6f, 3.6f) / tempo; var d = Out(0.5f + 1.7f * q, 0.05f); var t0 = Vector3.Lerp(soot * 1.6f, stone * 0.85f, MathF.Min(1, 0.30f + q)) * Rnd(0.9f, 1.1f);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(4f, 7f) * MathF.Max(0.85f, tempo) * SmokeLife, Size0 = s * 0.6f, Size1 = s * 2.8f, SizePow = 0.42f, Alpha = 0.84f, FadeIn = 0.02f, FadeOut = 0.88f, Gain = 1, Tint = t0, Tint1 = stone * Rnd(0.92f, 1.08f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.18f, 0.18f), Pos = pos + n * s * 0.6f, Vel = d * H * Rnd(0.22f, 0.62f) * k, Drag = k, Gravity = 0.25f, Wind = 0.35f, Frame0 = 6, Frame1 = 57, FramePow = 0.6f }, now + Rnd(0, 0.07f));
            }
            // rubble: pale and dark lumps, most of it small, a few real blocks that tumble straight down the face
            if (distance < 260)
            {
                int lumps = (int)((40 + 1.1f * p.Clods) * detail);
                for (int i = 0; i < lumps; i++)
                {
                    bool block = i < lumps / 9; float s = (block ? Rnd(0.07f, 0.16f) : Rnd(0.015f, 0.055f)) * MathF.Sqrt(v); var d = Out(block ? 0.9f : 1.3f, Rnd(-0.1f, 0.6f)); float fall = MathF.Sqrt(2 * (drop + 1) / 9.81f);
                    Add(new Particle { Sheet = Sheet.Clod, Life = 1.1f + fall * Rnd(1.0f, 1.5f), Size0 = s, Size1 = s, Alpha = 1, FadeOut = 0.12f, Gain = 1, Tint = _r.Next(10) < 6 ? stone * Rnd(0.75f, 1.15f) : stone * Rnd(0.22f, 0.45f), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-14, 14), Frame0 = _r.Next(4), Pos = pos + n * 0.1f + (side * Rnd(-0.3f, 0.3f) + other * Rnd(-0.3f, 0.3f)) * R, Vel = d * Rnd(2.5f, block ? 7f : 16f) * v, Gravity = 9.81f, Drag = block ? 0.08f : 0.3f, Floor = floor }, now + Rnd(0, 0.05f));
                }
            }
            int sparks = (int)((14 + p.Sparks) * 1.5f * detail); for (int i = 0; i < sparks; i++) Ember(pos + n * 0.1f, Out(1.6f) * (4f + 20f * Rnd(0, 1) * Rnd(0, 1)) * v, Rnd(0.2f, 0.7f), 1.1f, Rnd(1.8f, 3.4f), 0.1f, floor, now);
            // dust pouring down the face after the rubble, then rolling out along the ground
            int pour = drop < 1.5f ? 0 : Math.Max(2, (int)MathF.Round(9 * few));
            for (int i = 0; i < pour; i++)
            {
                float q = (i + Rnd(0, 1)) / pour, s = H * Rnd(0.055f, 0.095f), fall = MathF.Min(drop * 0.8f, H * 0.9f) * Rnd(0.5f, 1f), k = Rnd(0.9f, 1.4f) / tempo;
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(2.6f, 4.6f) * tempo * SmokeLife, Size0 = s * 0.6f, Size1 = s * 2.8f, SizePow = 0.6f, Alpha = 0.46f, FadeIn = 0.14f, FadeOut = 0.80f, Gain = 1, Tint = stone * Rnd(0.9f, 1.05f), Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.12f, 0.12f), Pos = pos + n * s * 1.1f + side * R * Rnd(-0.55f, 0.55f), Vel = (-up * fall + n * H * Rnd(0.02f, 0.14f)) * k, Drag = k, Wind = 0.25f, Frame0 = 8, Frame1 = 56, FramePow = 0.65f, Floor = floor }, now + 0.12f + 0.7f * q * tempo);
            }
            if (drop < 14)
            {
                int foot = Math.Max(3, (int)MathF.Round(11 * few)); float land = MathF.Sqrt(2 * drop / 9.81f); var foot0 = new Vector3(pos.X, floor, pos.Z); var flat = new Vector3(n.X, 0, n.Z); flat = flat.LengthSquared() < 0.01f ? Vector3.UnitZ : Vector3.Normalize(flat); var along = new Vector3(-flat.Z, 0, flat.X);
                for (int i = 0; i < foot; i++)
                {
                    float a = (i + Rnd(0.1f, 0.9f)) / foot * MathF.PI - MathF.PI / 2, s = H * Rnd(0.05f, 0.09f), k = 1.9f / tempo; var d = flat * (0.15f + MathF.Cos(a)) + along * MathF.Sin(a);
                    Add(new Particle { Sheet = Sheet.Smoke, Hug = true, Life = Rnd(2.8f, 5f) * tempo * SmokeLife, Size0 = s * 0.6f, Size1 = s * 3.2f, SizePow = 0.5f, Alpha = 0.40f / (1 + drop * 0.06f), FadeIn = 0.10f, FadeOut = 0.85f, Gain = 1, Tint = stone * Rnd(0.9f, 1.05f), Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Pos = foot0 + d * H * 0.05f + up * s * 0.5f, Vel = d * H * Rnd(0.35f, 0.85f) * k * 0.6f, Drag = k, Wind = 0.6f, Frame0 = 8, Frame1 = 54, FramePow = 0.6f, Floor = floor }, now + 0.06f + land * Rnd(0.8f, 1.2f));
                }
            }
            // what is left: a pale cloud leaning off the wall and climbing slowly
            int hang = distance > 300 ? 2 : Math.Max(3, (int)MathF.Round(10 * p.Smoke * few));
            for (int i = 0; i < hang; i++)
            {
                float q = (i + Rnd(0, 1)) / hang, s = H * Rnd(0.11f, 0.17f); var t0 = Vector3.Lerp(stone, soot * 3f, Rnd(0.05f, 0.40f));
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(7.5f, 12f) * MathF.Max(0.85f, tempo) * SmokeLife, Size0 = s * 0.8f, Size1 = s * 3.0f, SizePow = 0.55f, Alpha = 0.62f, FadeIn = 0.12f, FadeOut = 0.80f, Gain = 1, Tint = t0, Tint1 = Vector3.Lerp(t0, stone * 1.08f, 0.6f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.07f, 0.07f), Pos = pos + n * H * Rnd(0.12f, 0.34f) + side * H * Rnd(-0.16f, 0.16f) + up * H * Rnd(-0.08f, 0.16f), Vel = n * H * 0.06f + up * Rnd(0.35f, 1.1f) * v * (0.5f + q), Drag = 0.5f, Wind = 0.9f, Frame0 = 8, Frame1 = 58, FramePow = 0.65f }, now + 0.12f + 0.5f * q);
            }
            // plaster blown clean around the hole
            if (distance < 120) Smudge(pos, n, R * 0.8f, 0.55f, Rnd(5f, 8f), stone * 0.95f, now);
            for (int i = before; i < _ps.Count; i++) { var q = _ps[i]; if (!q.Lit || q.Sheet == Sheet.Clod) continue; q.Heart = pos + n * H * 0.25f; q.HeartR = H * 0.5f; _ps[i] = q; }
            if (p.Bubble > 0) Clearing(before, pos + n * R * 0.3f, R, p.Bubble * 0.5f, now);
        }

        // Bullet into a soldier: dust beaten out of the uniform, with a fine red mist inside it.
        void Body(Strike k, Vector3 pos, Vector3 n, float now, float distance, float sizeMul, float load)
        {
            float H = k.Height * sizeMul * Rnd(0.75f, 1.35f), tempo = MathF.Sqrt(H / 1.2f), detail = load * (distance > 120 ? 0.3f : distance > 50 ? 0.6f : 1f);
            var side = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var other = Vector3.Cross(n, side); float gore = k.Blood ? Blood : 0;
            var dir = Vector3.Normalize(n + side * Rnd(-0.35f, 0.35f) + other * Rnd(-0.35f, 0.35f) + Vector3.UnitY * Rnd(0.05f, 0.45f)); var cloth = new Vector3(0.58f, 0.54f, 0.47f) * Rnd(0.75f, 1.05f); var red = new Vector3(0.235f, 0.015f, 0.012f);
            // Every part of the cloud carries both: how much of each varies from puff to puff.
            Vector3 Mix(float blood) => Vector3.Lerp(cloth, red, Math.Clamp(blood * gore, 0, 0.92f));
            Add(new Particle { Sheet = (Sheet)((int)Sheet.Jet0 + _r.Next(3)), Shape = Shape.Jet, Dir = dir, Aspect = Rnd(1.0f, 1.6f), Life = 1.1f * tempo * Rnd(0.85f, 1.2f), Size0 = H * 0.46f, Size1 = H * 0.60f, SizePow = 0.6f, Alpha = 0.88f, FadeOut = 0.55f, Gain = 1, Tint = Mix(Rnd(0.70f, 0.86f)), Tint1 = Mix(0.50f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Pos = pos, Wind = 0.2f, Frame1 = 31, FramePow = 0.8333f }, now);
            if (distance > 200) return;
            // fine spray that blooms out and is gone in a moment
            for (int i = 0; i < 2; i++)
                Add(new Particle { Sheet = Sheet.Splat, Life = Rnd(0.22f, 0.42f), Size0 = H * 0.08f, Size1 = H * Rnd(0.26f, 0.40f), SizePow = 0.45f, Alpha = gore > 0 ? 0.50f : 0.3f, FadeOut = 1f, Gain = 1, Tint = Mix(0.85f), Lit = true, Rot = Rnd(0, 6), Flip = _r.Next(2) == 0, Pos = pos + dir * H * 0.06f, Vel = dir * H * 1.2f, Drag = 5, Bias = 0.05f }, now);
            // the mist: many thin overlapping puffs, redder near the wound, hanging and spreading
            int mist = Math.Max(3, (int)MathF.Round(14 * detail));
            for (int i = 0; i < mist; i++)
            {
                float h = (i + Rnd(0.2f, 0.9f)) / mist, s = H * Rnd(0.10f, 0.19f), kd = Rnd(3.8f, 6f) / tempo; float blood = Rnd(0.60f, 0.90f) * (1 - 0.35f * h);
                Add(new Particle { Sheet = Sheet.Smoke, Life = Rnd(1.1f, 2.4f) * tempo * SmokeLife, Size0 = s * 0.5f, Size1 = s * 3.2f, SizePow = 0.5f, Alpha = 0.44f, FadeIn = 0.04f, FadeOut = 0.94f, Gain = 1, Tint = Mix(blood), Tint1 = Mix(blood * 0.60f), Fades = true, Lit = true, Flip = _r.Next(2) == 0, Rot = Rnd(-3, 3), Spin = Rnd(-0.3f, 0.3f), Pos = pos + n * s * 0.4f, Vel = (dir * (0.1f + 0.75f * h) + side * Rnd(-0.20f, 0.20f) + other * Rnd(-0.20f, 0.20f)) * H * kd, Drag = kd, Wind = 0.5f, Frame0 = 12, Frame1 = 60, FramePow = 0.7f, Bias = Rnd(-0.05f, 0.08f) }, now);
            }
            int drops = gore <= 0 || distance > 70 ? 0 : (int)(16 * detail * gore);
            for (int i = 0; i < drops; i++)
                Add(new Particle { Sheet = Sheet.Clod, Life = Rnd(0.35f, 0.9f), Size0 = Rnd(0.004f, 0.011f), Size1 = 0.003f, SizePow = 1, Alpha = 0.9f, FadeOut = 0.4f, Gain = 1, Tint = red * Rnd(0.5f, 1f), Lit = true, Rot = Rnd(0, 6), Spin = Rnd(-9, 9), Frame0 = _r.Next(4), Pos = pos + n * 0.02f, Vel = Vector3.Normalize(dir + side * Rnd(-0.6f, 0.6f) + other * Rnd(-0.6f, 0.6f)) * Rnd(0.8f, 4.2f), Gravity = 9.81f, Drag = 1.5f }, now);
        }

        void Add(Particle p, float birth) { if (_ps.Count >= 8000) return; p.Birth = birth; if (p.SizePow == 0) p.SizePow = 1; if (p.FramePow == 0) p.FramePow = 1; if (p.Aspect == 0) p.Aspect = 1; p.Rank = Rnd(0, 1); if (p.Floor == 0) p.Floor = float.MinValue; _ps.Add(p); }

        Vector3 At(in Particle p, float t)
        {
            // Closed-form motion with linear drag, so frame rate never changes the result.
            Vector3 q;
            var g = new Vector3(0, -p.Gravity, 0);
            if (p.Drag > 0.01f) { float k = p.Drag, e = (1 - MathF.Exp(-k * t)) / k; q = p.Pos + p.Vel * e + g * ((t - e) / k); }
            else q = p.Pos + p.Vel * t + g * (0.5f * t * t);
            var w = Wind; if (p.Hug) { float h2 = p.Vel.X * p.Vel.X + p.Vel.Z * p.Vel.Z, b = w.X * p.Vel.X + w.Z * p.Vel.Z; if (b < 0 && h2 > 1e-4f) w -= new Vector3(p.Vel.X, 0, p.Vel.Z) * (b / h2); } // dust thrown outwards is never blown back over the crater
            return q + w * (p.Wind * t * t / (t + 1.5f));
        }

        static float Smooth(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }

        // How much of something still shows through the scene's fog. Same formulas as the game's own scenery shaders (read from their compiled code, 2026-12-26):
        // straight distance to the eye, thinner fog higher up, and a vision limit past which nothing shows (it starts to bite at 0.8 of the limit).
        public float FogBase, FogFall, FogLimit, EyeY; // height the fog thins from, how fast (0 = not at all), metres one can see (1 or less = no limit), height of the eye
        public Haze Fog = Haze.Exponential; public float FogStart, FogEnd = 1000; // start and end matter to linear fog only
        float Clear(float density, float dist, float y)
        {
            if (density <= 0 || dist <= 0) return 1; float seen = 1;
            if (FogLimit > 1) { seen = 1 - Smooth(FogLimit * 0.8f, FogLimit, dist); if (seen <= 0) return 0; }
            if (FogFall != 0)
            {
                float a = Math.Clamp((EyeY - FogBase) * FogFall, -20, 20), b = Math.Clamp((y - FogBase) * FogFall, -20, 20);
                dist *= MathF.Min(1, MathF.Abs(b - a) > 1e-4f ? (MathF.Exp(-a) - MathF.Exp(-b)) / (b - a) : MathF.Exp(-a));
            }
            if (Fog == Haze.Linear) return MathF.Min(seen, FogEnd <= FogStart ? dist < FogEnd ? 1 : 0 : Math.Clamp((FogEnd - dist) / (FogEnd - FogStart), 0, 1));
            float x = density * dist; return MathF.Min(seen, MathF.Exp(Fog == Haze.Squared ? -x * x : -x));
        }

        // A blast is a stack of see-through pictures. Fading each by the fog on its own leaves the stack far too solid (ten at 20% add up to 89%),
        // so fade each just enough that the whole stack ends up at 'clear' times what it would hide without fog.
        public static float Stack = 2; // fitted with the preview tool's 'fog' mode
        static float Veil(float alpha, float clear, float n)
        {
            if (clear >= 1 || alpha <= 0) return alpha; if (clear <= 0) return 0; if (n <= 1) return alpha * clear;
            return 1 - MathF.Pow(1 - clear * (1 - MathF.Pow(1 - MathF.Min(alpha, 1), n)), 1 / n);
        }

        // light: colour of daylight falling on smoke. fogDensity: 0 = no fog; see Clear.
        public void Build(Vector3 cam, Vector3 right, Vector3 up, Vector3 fwd, float now, Vector3 light, float fogDensity)
        {
            _n = 0; _k = 0; EyeY = cam.Y; float cover = 0, kx = MathF.Sqrt(1 + ViewX * ViewX), ky = MathF.Sqrt(1 + ViewY * ViewY);
            float want = Coverage > SmokeBudget ? MathF.Max(0.3f, SmokeBudget / Coverage * _keep) : MathF.Min(1, _keep * 1.02f); _keep += (want - _keep) * 0.08f;
            for (int i = _ps.Count - 1; i >= 0; i--)
            {
                var p = _ps[i]; float age = now - p.Birth;
                if (age >= p.Life || age < -15f) { _ps[i] = _ps[_ps.Count - 1]; _ps.RemoveAt(_ps.Count - 1); continue; }
                if (age < 0) continue;
                if (p.Anchor != null) { bool flame = p.Sheet is Sheet.Blaze or Sheet.Burst || p.Sheet is Sheet.Jet0 or Sheet.Jet1 && !p.Lit /* the mod's own tongues of flame */, spare = p.Anchor.Shared && p.Rank > 0.45f && flame; p.Pos += p.Anchor.Offset; p.Anchor = null; if (spare) p.Life = 0; _ps[i] = p; if (spare) continue; } // starts where its carrier is now, then is left behind
                float t = age / p.Life;
                float alpha = p.Alpha * (p.FadeIn > 0 ? Math.Min(1, t / p.FadeIn) : 1) * (p.FadeOut > 0 ? 1 - Smooth(1 - p.FadeOut, 1, t) : 1);
                Vector3 rgb = (p.Fades ? Vector3.Lerp(p.Tint, p.Tint1, Smooth(0.08f, 0.5f, t)) : p.Tint) * p.Gain;
                if (p.Sheet == Sheet.Fire || p.Sheet == Sheet.Fire1) rgb = Vector3.Lerp(new Vector3(1f, 0.74f, 0.46f) * p.Gain, light * 0.8f, Smooth(0.14f, 0.42f, t));
                else if (p.Sheet == Sheet.Spark)
                {
                    // White-hot, then yellow, orange and a dull red as it cools, with a slight flicker.
                    float k = (1 - t) * (1 - t), b = p.Gain * (0.5f + 4.3f * k) * (0.82f + 0.18f * MathF.Sin(age * 70 + p.Rank * 50)); rgb = new Vector3(b, b * (0.15f + 0.46f * k), b * (0.015f + 0.22f * k * k));
                }
                else if (p.Lit) rgb *= light;
                if (p.Shape == Shape.Trail) { Trail(p, age, t, alpha, rgb, cam, fwd, fogDensity); continue; }

                var c = At(p, age);
                if (p.Gravity > 0 && c.Y < p.Floor) continue;
                if (p.Hug && p.Land != null) c.Y += MathF.Max(-p.Land.Radius, p.Land.At(c.X - p.Origin.X, c.Z - p.Origin.Z));
                var d = c - cam; float depth = Vector3.Dot(d, fwd), size = p.Size0 + (p.Size1 - p.Size0) * MathF.Pow(t, p.SizePow);
                if (depth < -size) continue;
                if (now < p.GapUntil + HoldTail)
                {
                    // Held in close and solid until the shockwave has passed, then let go. How far a picture reaches depends on how far its animation has run.
                    float ran = p.Frame0 + (p.Frame1 - p.Frame0) * MathF.Pow(t, p.FramePow); if (p.Sheet is Sheet.Plume0 or Sheet.Plume1) ran = 7 + ran * 18 / 31; // the columns' pictures start with the column half grown
                    float shown = p.Sheet >= Sheet.Glow || p.Sheet == Sheet.Smoke ? 0.8f : MathF.Sqrt(Math.Clamp(ran / (Frames[(int)p.Sheet] * 0.5f), 0.02f, 1));
                    var o = c - p.Gap; float far = o.Length() + size * shown * (p.Shape == Shape.Upright ? 2 * MathF.Max(1, p.Aspect) : p.Shape == Shape.Jet ? 2 : 1), free = Smooth(p.GapUntil - 0.26f, p.GapUntil + HoldTail, now);
                    float room = p.GapR * (1.0f + 0.9f * Math.Clamp(1 - (p.GapUntil - now) / 0.38f, 0, 1)), k = far <= room ? 1 : room / far; k = 1 - (1 - GapFloor) * (1 - k) * (1 - free);
                    if (k < 0.999f) { c = new Vector3(p.Gap.X + o.X * k, o.Y > 0 ? p.Gap.Y + o.Y * k : c.Y, p.Gap.Z + o.Z * k); size *= k; d = c - cam; depth = Vector3.Dot(d, fwd); }
                }
                float dist = d.Length(); if (p.Sheet == Sheet.Clod) size = MathF.Max(size, dist * 0.0007f); else if (p.Shape == Shape.Spark) { float thin = dist * 0.0008f; if (size < thin) { alpha *= MathF.Sqrt(size / thin); size = thin; } } // thinner than a pixel: fainter, not fatter
                // Off screen, or too small to see: skip before doing any real work.
                float reach = size * (p.Shape == Shape.Upright || p.Shape == Shape.Jet ? 2.6f * MathF.Max(1, p.Aspect) : 1.5f) + (p.Shape == Shape.Spark ? 1.4f : 0);
                if (MathF.Abs(Vector3.Dot(d, right)) > MathF.Max(0, depth) * ViewX + reach * kx || MathF.Abs(Vector3.Dot(d, up)) > MathF.Max(0, depth) * ViewY + reach * ky) continue;
                if (size < dist * 0.0004f) continue;
                float clear = Clear(fogDensity, dist, c.Y); if (clear <= 0) continue;
                if (Big(p.Sheet)) alpha *= Smooth(0.15f, 1f, dist / MathF.Max(0.5f, size)) ; // never slap a flat card on the camera
                alpha = Veil(alpha, clear, p.Sheet >= Sheet.Glow ? 1 : Stack);
                if (p.Sheet == Sheet.Smoke)
                {
                    if (_keep < 0.99f && t > 0.1f) alpha *= 1 - Smooth(_keep - 0.06f, _keep + 0.06f, p.Rank) ;
                    float w = MathF.Min(1, size * 0.55f / (dist * MathF.Min(ViewY, 10))); cover += w * w * MathF.Min(1, alpha * 4);
                }
                if (alpha < (p.Sheet == Sheet.Smoke && t > 0.3f ? 0.014f : 0.004f)) continue;
                Vector3 ax, ay;
                if (p.Shape == Shape.Spark)
                {
                    var v = At(p, age + 0.01f) - c; var sd = v - Vector3.Dot(v, fwd) * fwd; float l = sd.Length(); if (l < 1e-5f) continue;
                    ay = sd / l * MathF.Max(size, p.Sheet == Sheet.Clod ? MathF.Min(size * 9 + 0.01f, 0.04f + l * 0.45f) : MathF.Min(1.1f, l * 1.35f)); ax = Vector3.Normalize(Vector3.Cross(sd, fwd)) * size;
                }
                else if (p.Shape == Shape.Upright)
                {
                    var flat = new Vector3(d.X, 0, d.Z); flat = flat.LengthSquared() < 1e-4f ? Vector3.UnitZ : Vector3.Normalize(flat);
                    // Lean towards the view when seen from above so the jets never go paper thin.
                    float look = Math.Clamp(-Vector3.Dot(fwd, Vector3.UnitY), 0, 1); var uy = Vector3.Normalize(Vector3.Lerp(Vector3.UnitY, up, look * 0.8f));
                    ax = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, flat)) * size; ay = (uy + ax * (p.Rot / size)) * (size * p.Aspect); c += ay;
                }
                else if (p.Shape == Shape.Jet)
                {
                    // Turns about its own axis to face the viewer; fades when looked at end-on, where the haze takes over.
                    var dir = p.Dir; if (p.Topple > 0) dir = Vector3.Normalize(dir + new Vector3(dir.X, -0.45f, dir.Z) * (p.Topple * t)); // the far end arcs over and comes down further out
                    var x = Vector3.Cross(dir, d); float l = x.Length(); if (l < 1e-4f) continue;
                    alpha *= Big(p.Sheet) ? Smooth(0.04f, 0.22f, l / MathF.Max(1e-3f, dist)) : Smooth(0.10f, 0.45f, l / MathF.Max(1e-3f, dist)); if (alpha < 0.004f) continue;
                    // Lags behind the viewer instead of always facing them: walking round it, it is seen a little side-on, narrows and turns
                    // like a solid thing would, but never swaps picture and never lags by more than MaxLag. Its first view is as before.
                    var view = x / l; if (p.Face == default) { p.Face = view; _ps[i] = p; }
                    var face0 = Vector3.Normalize(p.Face - Vector3.Dot(p.Face, dir) * dir); float full = MathF.Atan2(Vector3.Dot(Vector3.Cross(face0, view), dir), Vector3.Dot(face0, view)), an = full - Math.Clamp(full * (1 - HalfTurn), -MaxLag, MaxLag);
                    var axis = face0 * MathF.Cos(an) + Vector3.Cross(dir, face0) * MathF.Sin(an);
                    ax = axis * (size * 0.5f * p.Aspect); ay = dir * size; c += ay;
                }
                else if (p.Shape == Shape.Flat) { var a1 = Vector3.Normalize(Vector3.Cross(p.Dir, MathF.Abs(p.Dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var a2 = Vector3.Cross(p.Dir, a1); float cs = MathF.Cos(p.Rot), sn = MathF.Sin(p.Rot); ax = (a1 * cs + a2 * sn) * size; ay = (a2 * cs - a1 * sn) * size; }
                else { float r = p.Rot + p.Spin * age, cs = MathF.Cos(r), sn = MathF.Sin(r); ax = (right * cs + up * sn) * size; ay = (up * cs - right * sn) * size; }
                if (p.Flip) ax = -ax;
                // Pull big cards towards the camera: hides the hard line where they cut the ground.
                if (Big(p.Sheet) && dist > size * 1.5f) { float pull = MathF.Min(size * (SoftEdges ? 0.15f : 0.45f), dist * 0.3f), k = (dist - pull) / dist; c = cam + (c - cam) * k; ax *= k; ay *= k; }
                float key = dist - p.Bias; var soft = p.Shape == Shape.Flat ? Soft.Hard : size > 2.2f ? Soft.Large : size > 0.45f ? Soft.Medium : Soft.Small; var land = p.Shape == Shape.Upright ? p.Land : null;

                if (p.Sheet >= Sheet.Glow) { Cell(p.Sheet, (int)p.Frame0, out var a0, out var a1); Quad(c, ax, ay, a0, a1, new Vector4(rgb, alpha), key, soft); continue; }
                int last = Frames[(int)p.Sheet] - 1; float f = MathF.Min(last, p.Frame0 + (p.Frame1 - p.Frame0) * MathF.Pow(t, p.FramePow)); int f0 = (int)f, f1 = Math.Min(last, f0 + 1); float m = f - f0;
                if (f1 == f0) m = 0;
                float edge = p.Sheet == Sheet.Smoke && t > 0.12f ? 0.22f : age < 1.2f ? 0 : 0.08f, mix = !Smoothing || !Lean ? m : Math.Clamp((m - edge) / (1 - 2 * edge), 0, 1); // how far the next picture has taken over
                // Cross-fade so that old plus new always add up to one picture: the old one must be gone by the time it is dropped.
                bool slow = p.Sheet is Sheet.Plume0 or Sheet.Plume1; if (slow) mix = mix * mix * (3 - 2 * mix);
                float solid = slow ? alpha * 0.95f : MathF.Min(0.97f, alpha * 0.9f), w0 = Smoothing ? (1 - mix) / (1 - mix * solid) : 1, near = size / dist;
                int div = !Smoothing ? 1 : near > 0.22f ? 8 : near > 0.08f ? 4 : near > 0.025f ? 2 : 1; if (p.Sheet == Sheet.Smoke && div > 4) div = 4; // smoke moves gently
                if (p.Shape == Shape.Jet && Big(p.Sheet)) div = near > 0.13f ? Math.Min(div, 4) : Math.Min(div, 2); // many overlap, so each can be coarser
                if (_n > Budget * 0.7f) div = 1; else if (_n > Budget * 0.45f) div = Math.Min(div, 2);
                if (land != null) div = Math.Max(div, near > 0.10f ? 8 : 4);
                // Treat the card as a rounded body and shade it by the sun, so its light and dark sides are right from every angle.
                _shade = Relief > 0 && p.Lit && p.Sheet != Sheet.Fire && p.Sheet != Sheet.Fire1;
                if (_shade)
                {
                    _round = p.Shape == Shape.Billboard; float lx = ax.Length(), ly = ay.Length(); _nx = ax / MathF.Max(1e-5f, lx); _ny = ay / MathF.Max(1e-5f, ly); _nz = -d / MathF.Max(1e-5f, dist);
                    if (p.HeartR > 0) { var o = (c - p.Heart) / p.HeartR; float ol = o.Length(); if (ol > 1) o /= ol; rgb *= 1 + 0.55f * Relief * Vector3.Dot(o, Sun); }
                    if (div == 1 && near > 0.018f && _n < Budget * 0.45f) div = 2;
                }
                int start = _n;
                if (w0 > 0.004f) Card(p.Sheet, f0, -m, 0, div, c, ax, ay, new Vector4(rgb, alpha * w0), land, size);
                if (mix > 0.004f) Card(p.Sheet, f1, 1 - m, 2, div, c, ax, ay, new Vector4(rgb, alpha * mix), land, size);
                if (_n > start) { _keys[_k].Depth = key; _keys[_k].Start = start; _keys[_k].Soft = soft; _keys[_k++].Count = _n - start; }
            }
            Coverage = cover; GroupCount = _k;
            Array.Sort(_keys, 0, _k, Far.I);
            int at = 0; for (int i = 0; i < _k; i++) { Array.Copy(_raw, _keys[i].Start * 4, Vertices, at * 4, _keys[i].Count * 4); Groups[i] = new Group { Distance = MathF.Max(0, _keys[i].Depth), Start = at, Count = _keys[i].Count, Soft = _keys[i].Soft }; at += _keys[i].Count; }
            QuadCount = at;
        }

        // One animation frame as a small grid whose picture is bent along the recorded motion, so it keeps moving between frames.
        // On uneven ground the foot of the card follows the terrain, and where the ground drops away it fades instead of ending in a straight line.
        void Card(Sheet sh, int frame, float amount, int dirOffset, int div, Vector3 c, Vector3 ax, Vector3 ay, Vector4 col, Land land, float size)
        {
            if (col.W < 0.003f || _n + div * div > MaxQuads) return;
            bool bent = _flow != null && Smoothing && MathF.Abs(amount) > 0.02f; ulong mask = Trim && _mask != null ? (bent ? _wide : _mask)[First[(int)sh] + frame] : ulong.MaxValue; if (mask == 0) return;
            Cell(sh, frame, out var u0, out var u1); var du = u1 - u0; int b = (First[(int)sh] + frame) * V * V * 4 + dirOffset, step = G / div; bool bend = _flow != null && Smoothing;
            // Only the part of the card that holds a picture.
            int i0 = 0, i1 = G, j0 = 0, j1 = G;
            if (mask != ulong.MaxValue)
            {
                ulong cols = mask; cols |= cols >> 32; cols |= cols >> 16; cols |= cols >> 8; cols &= 255;
                i0 = BitOperations.TrailingZeroCount(cols); i1 = 32 - BitOperations.LeadingZeroCount((uint)cols);
                j0 = BitOperations.TrailingZeroCount(mask) / 8; j1 = (63 - BitOperations.LeadingZeroCount(mask)) / 8 + 1;
            }
            for (int i = i0; ; i = Math.Min(i + step, i1))
            {
                float x = i / (float)G, drop = 0, hole = 0;
                if (land != null) { float h = land.At(ax.X * (x * 2 - 1), ax.Z * (x * 2 - 1)); drop = Math.Clamp(h, -0.45f * size, 0.6f * size); hole = Smooth(0.3f, 0.8f, -h / size); }
                for (int j = j0; ; j = Math.Min(j + step, j1))
                {
                    float y = j / (float)G, u = x, v = y; int g = i + j * V; if (bend) { int o = b + g * 4; u = Math.Clamp(x + _flow[o] * amount, 0, 1); v = Math.Clamp(y + _flow[o + 1] * amount, 0, 1); }
                    ref var q = ref _grid[g]; q.P = c + ax * (x * 2 - 1) + ay * (y * 2 - 1); q.UV = new Vector2(u0.X + du.X * u, u0.Y + du.Y * v); q.C = col;
                    if (_shade)
                    {
                        float X = x * 2 - 1, Y = _round ? y * 2 - 1 : 0.25f, r2 = X * X + Y * Y; var nrm = _nx * X + _ny * Y + _nz * MathF.Sqrt(MathF.Max(0, 1 - r2)); if (r2 > 1) nrm /= MathF.Sqrt(r2);
                        float l = 1 + Relief * 0.8f * (Vector3.Dot(nrm, Sun) - 0.12f); q.C.X *= l; q.C.Y *= l; q.C.Z *= l;
                    }
                    if (land != null) { q.P.Y += drop * (1 - 0.65f * y); q.C.W *= 1 - hole * (1 - Smooth(0.08f, 0.5f, y)); }
                    if (j == j1) break;
                }
                if (i == i1) break;
            }
            for (int j = j0; j < j1; j += step) for (int i = i0; i < i1; i += step)
            {
                int ni = Math.Min(i + step, i1), nj = Math.Min(j + step, j1), g = i + j * V, g1 = i + nj * V, g2 = ni + nj * V, g3 = ni + j * V;
                if (step < 4 && mask != ulong.MaxValue) { ulong need = 0; for (int r = j; r < nj; r++) need |= ((1UL << (ni - i)) - 1) << (i + r * 8); if ((mask & need) == 0) continue; } // nothing there, nothing to draw
                int o = _n++ * 4; _raw[o] = _grid[g]; _raw[o + 1] = _grid[g1]; _raw[o + 2] = _grid[g2]; _raw[o + 3] = _grid[g3];
            }
        }
        sealed class Far : IComparer<Key> { public static readonly Far I = new Far(); public int Compare(Key a, Key b) => b.Depth.CompareTo(a.Depth); }

        void Trail(in Particle p, float age, float t, float alpha, Vector3 rgb, Vector3 cam, Vector3 fwd, float fog)
        {
            const int Seg = 14; float start = MathF.Max(0, age - 1.5f);
            Cell(Sheet.Streak, 0, out var u0, out var u1);
            Vector3 prev = default, prevSide = default; float prevA = 0; bool has = false;
            for (int i = 0; i <= Seg; i++)
            {
                float s = start + (age - start) * i / Seg; var q = At(p, s); if (q.Y < p.Floor) break;
                float old = MathF.Max(0, age - s); q += Wind * (0.4f * old);
                var tan = At(p, s + 0.02f) - At(p, s); var side = Vector3.Cross(tan, q - cam); float l = side.Length(); if (l < 1e-6f) continue;
                float w = p.Size0 + (p.Size1 - p.Size0) * MathF.Min(1, old / 1.2f);
                side *= w / l; float a = alpha * (1 - MathF.Pow(old / 1.5f, 1.2f) * 0.95f) * MathF.Min(1, s / 0.08f) * Clear(fog, (q - cam).Length(), q.Y); a = Math.Clamp(a, 0, 1);
                if (has && _n < MaxQuads)
                {
                    float v0 = u0.Y + (u1.Y - u0.Y) * (i - 1f) / Seg, v1 = u0.Y + (u1.Y - u0.Y) * i / Seg; int o = _n * 4;
                    _raw[o] = new Vertex { P = prev - prevSide, UV = new Vector2(u0.X, v0), C = new Vector4(rgb, prevA) };
                    _raw[o + 1] = new Vertex { P = q - side, UV = new Vector2(u0.X, v1), C = new Vector4(rgb, a) };
                    _raw[o + 2] = new Vertex { P = q + side, UV = new Vector2(u1.X, v1), C = new Vector4(rgb, a) };
                    _raw[o + 3] = new Vertex { P = prev + prevSide, UV = new Vector2(u1.X, v0), C = new Vector4(rgb, prevA) };
                    _keys[_k].Depth = (q - cam).Length(); _keys[_k].Soft = Soft.Medium; _keys[_k].Start = _n++; _keys[_k++].Count = 1;
                }
                prev = q; prevSide = side; prevA = a; has = true;
            }
        }

        void Quad(Vector3 c, Vector3 ax, Vector3 ay, Vector2 u0, Vector2 u1, Vector4 col, float key, Soft soft)
        {
            if (_n >= MaxQuads) return; int o = _n * 4;
            _raw[o] = new Vertex { P = c - ax - ay, UV = u0, C = col };
            _raw[o + 1] = new Vertex { P = c - ax + ay, UV = new Vector2(u0.X, u1.Y), C = col };
            _raw[o + 2] = new Vertex { P = c + ax + ay, UV = u1, C = col };
            _raw[o + 3] = new Vertex { P = c + ax - ay, UV = new Vector2(u1.X, u0.Y), C = col };
            _keys[_k].Depth = key; _keys[_k].Soft = soft; _keys[_k].Start = _n++; _keys[_k++].Count = 1;
        }

        // Atlas: 4x4 quadrants (fire smoke mortar artillery / jets x3, sprites over water / fire1 mortar1-2 artillery1 / artillery2 grenade0-2). UV origin bottom-left; u0 = lower-left corner.
        static void Cell(Sheet s, int frame, out Vector2 u0, out Vector2 u1)
        {
            float x, y, w = 1 / 32f, h = 1 / 32f;
            if (s is Sheet.Blaze or Sheet.Burst) { int n = s == Sheet.Blaze ? 7 : 9; w = h = 0.25f / n; x = (s == Sheet.Blaze ? 0 : 0.25f) + frame % n * w; y = 1 + frame / n * h; }
            else if (s is Sheet.Plume0 or Sheet.Plume1) { h = 1 / 16f; x = (s == Sheet.Plume0 ? 0.5f : 0.75f) + frame % 8 * w; y = 1 + frame / 8 * h; }
            else if (s <= Sheet.Artillery) { x = (int)s * 0.25f + frame % 8 * w; y = frame / 8 * h; }
            else if (s <= Sheet.Water) { h = 1 / 16f; x = (s - Sheet.Jet0) * 0.25f + frame % 8 * w; y = 0.25f + (s == Sheet.Water ? 0.0625f : 0) + frame / 8 * h; }
            else if (s < Sheet.Glow) { int q = s - Sheet.Fire1; x = q % 4 * 0.25f + frame % 8 * w; y = 0.5f + q / 4 * 0.25f + frame / 8 * h; }
            else if (s == Sheet.Clod) { w = 1 / 64f; h = 1 / 64f; x = 0.875f + frame % 4 * w; y = 0.25f; }
            else if (s == Sheet.Ring || s == Sheet.Spark) { x = s == Sheet.Ring ? 0.875f : 0.90625f; y = 0.25f + 192 / 8192f; }
            else { w = 1 / 16f; h = 1 / 16f; x = 0.75f + (s == Sheet.Streak ? w : s == Sheet.Splat ? 3 * w : 0); y = 0.25f; }
            const float ix = 0.0002f, iy = 0.0002f; u0 = new Vector2(x + ix, 1 - (y + h) * _tall + iy); u1 = new Vector2(x + w - ix, 1 - y * _tall - iy);
        }
    }
}
