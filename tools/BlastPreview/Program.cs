using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using BlastFX;

// Software-renders the mod's real quad output, using the same blend as the in-game shader.
static class Program
{
    const string Bundles = @"C:\Games\Steam\steamapps\common\Easy Red 2\Easy Red 2_Data\StreamingAssets\CorvoBundles";
    static Vector3 Ground = new(0.52f, 0.43f, 0.32f);
    static readonly Vector3 Soil = new(0.262f, 0.188f, 0.127f);
    static byte[] tex; static readonly float[] Lin = Build();
    static float[] Build() { var l = new float[256]; for (int i = 0; i < 256; i++) l[i] = MathF.Pow(i / 255f, 2.2f); return l; }
 static int TW, TH; static int W = 640, H = 360; static float[] fb, zb; static Func<float, float, float> Height = (x, z) => 0; static float Yaw = 0; static Vector3 Eye = new(0, 1.7f, 0); static bool Soften = true; static bool Slab, House;
    static void Main(string[] a)
    {
        if (a[0] == "art") { var sw = System.Diagnostics.Stopwatch.StartNew(); foreach (var set in new[] { GameArt.Bundles }) { sw.Restart(); var r = GameArt.Load(Bundles, set, GameArt.Flames, out var bad); Console.WriteLine($"{set[0]}: {r[0]?.Length} {r[1]?.Length} in {sw.ElapsedMilliseconds} ms {bad}"); } return; }
        if (a[0] == "selftest") { LoadFlow(a[1]); Art(); SelfTest(); OrderTest(); Battle(); return; }
        string atlas = a[0], outp = a[1], mode = a[2];
        BlastCore.Oomph = Environment.GetEnvironmentVariable("OLDSHELL") != "1"; BlastCore.Gap = Environment.GetEnvironmentVariable("NOGAP") != "1"; LoadFlow(atlas); var raw = Atlas.Raw(Path.Combine(atlas, "atlas.tex")); var art = Art(); if (art != null) raw = GameArt.Extend(raw, art); TW = 8192; TH = art != null ? 10240 : 8192; tex = Atlas.Decode(raw, TW, TH);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outp)));
        if (mode is "impacts" or "burst") Ground = new(0.13f, 0.125f, 0.07f);
        if (mode == "impacts")
        {
            (string n, Surface s, Vector3 nrm)[] rows = { ("ImpactFX", Surface.Soil, Vector3.UnitY), ("ImpactFX", Surface.Masonry, Vector3.Normalize(new(1, 0, -0.5f))), ("impactFX_water", Surface.Water, Vector3.UnitY), ("impactFX_autocannon", Surface.Soil, Vector3.UnitY) }; float[] times = { 0.04f, 0.12f, 0.25f, 0.45f, 0.75f, 1.2f, 1.8f };
            W = 270; H = 270; var sheet = new byte[W * times.Length * H * rows.Length * 4];
            for (int n = 0; n < rows.Length; n++) { var k = Strike.All[rows[n].n]; var c = new BlastCore(); c.Seed(n + 5); bool wall = rows[n].nrm.Y < 0.5f; c.Hit(k, rows[n].s, wall ? new Vector3(-0.6f, 1.3f, 0) : Vector3.Zero, rows[n].nrm, Soil, 0, 6, 1);
                float dist = MathF.Max(2.2f, k.Height * 2.6f); for (int t = 0; t < times.Length; t++) { Draw(c, dist, wall ? 1.3f : k.Height * 0.5f, times[t]); Copy(sheet, W * times.Length, t * W, n * H); } }
            Png.Save(outp, sheet, W * times.Length, H * rows.Length);
        }
        else if (mode == "variety")
        {
            W = 1500; H = 520; var c = new BlastCore(); c.Seed(int.Parse(a[3])); for (int i = 0; i < 9; i++) c.Hit(Strike.All[i > 6 ? "impactFX_water" : "ImpactFX"], i > 6 ? Surface.Water : Surface.Soil, new((i - 4) * 1.5f, 0, 0), Vector3.UnitY, Soil, 0, 8, 1);
            Draw(c, 5.2f, 0.9f, 0.42f); var one = new byte[W * H * 4]; Copy(one, W, 0, 0); Png.Save(outp, one, W, H);
        }
        else if (mode == "trimcheck")
        {
            // Skipping empty space must not change the picture: draw both ways and compare.
            W = 400; H = 320; double worst = 0, sum = 0; int cnt = 0;
            foreach (var nm in new[] { "explosion_mortar", "explosion_big", "explosion_medium", "explosion_grenade", "plane_crash", "vehicle_fuel" }) foreach (float at in new[] { 0.1f, 0.4f, 0.9f, 2f, 4f })
            {
                float[] keep = null; foreach (bool trim in new[] { false, true }) { BlastCore.Trim = trim; var c = new BlastCore(); c.Seed(4); var p = Profile.All[nm]; c.Spawn(p, new(0, p.Clods > 0 ? 0 : 1.6f, 0), p.Clods > 0, Soil, 0, 30); Draw(c, MathF.Max(8, p.Column * 1.6f), MathF.Max(2, p.Column * 0.4f), at); if (!trim) { keep = fb; continue; }
                    double m = 0; for (int i = 0; i < fb.Length; i++) { double d = Math.Abs(MathF.Pow(Math.Clamp(fb[i], 0, 1), 0.4545f) - MathF.Pow(Math.Clamp(keep[i], 0, 1), 0.4545f)); m = Math.Max(m, d); sum += d; cnt++; } worst = Math.Max(worst, m); if (m > 0.06) Console.WriteLine($"  {nm} at {at}s: largest change {m * 255:0}/255"); }
            }
            Console.WriteLine($"trimming empty space: average change {sum / cnt * 255:0.000}/255, largest {worst * 255:0}/255");
        }
        else if (mode == "orbit")
        {
            // orbit <effect> <time> : one blast frozen in time, seen while walking around it, then from above
            var p = Profile.All[a[3]]; float at = float.Parse(a[4]); float[] yaw = { 0, 30, 60, 90, 150, 40 }; W = 330; H = 300; var sheet = new byte[W * 6 * H * 4]; Ground = new(0.16f, 0.15f, 0.10f);
            for (int i = 0; i < 6; i++) { var c = new BlastCore(); c.Seed(a.Length > 5 ? int.Parse(a[5]) : 8); c.Spawn(p, Vector3.Zero, true, Soil, 0, 40); Yaw = yaw[i] / 57.3f; float d = p.Column * 1.8f; Eye = new(0, i == 5 ? d * 0.9f : 1.7f, 0); Draw(c, i == 5 ? d * 0.9f : d, p.Column * 0.38f, at); Copy(sheet, W * 6, i * W, 0); }
            Png.Save(outp, sheet, W * 6, H);
        }
        else if (mode == "fogshow")
        {
            // fogshow <share left> <effect:time,...> : rows of blasts in fog; left = each picture faded on its own (0.25.0), middle = now, right = true fog
            float left = float.Parse(a[3]); Ground = new(0.16f, 0.15f, 0.10f); W = 560; H = 400; var list = a[4].Split(','); var sheet = new byte[W * 3 * H * list.Length * 4];
            for (int r = 0; r < list.Length; r++) for (int k = 0; k < 3; k++)
            {
                var it = list[r].Split(':'); var p = Profile.All[it[0]]; BlastCore.Stack = k == 0 ? 1 : 2; FogC = k == 2 ? 1 : left; var c = new BlastCore(); c.Seed(8); float dist = MathF.Max(p.Column * 1.9f, p.Radius * 3.2f);
                c.Spawn(p, Vector3.Zero, p.Clods > 0, Soil, 0, dist); Draw(c, dist, p.Column * 0.42f, float.Parse(it[1])); if (k == 2) for (int i = 0; i < fb.Length; i++) { float fc = i % 3 == 0 ? FogCol.X : i % 3 == 1 ? FogCol.Y : FogCol.Z; fb[i] = fc + (fb[i] - fc) * left; } Copy(sheet, W * 3, k * W, r * H);
            }
            Png.Save(outp, sheet, W * 3, H * list.Length);
        }
        else if (mode == "fog")
        {
            // fog <share left> [sheet effect,time] : how solid blasts look in fog against what a proper fog would show, for several stack sizes
            float left = float.Parse(a[3]); Ground = new(0.16f, 0.15f, 0.10f); W = 320; H = 240; var stacks = new[] { 1f, 1.5f, 2, 2.5f, 3, 4 };
            Console.WriteLine($"fog leaves {left}: contrast against the right amount (1.00 = right)  stack " + string.Join("  ", stacks));
            foreach (var nm in new[] { "explosion_big", "explosion_medium", "explosion_mortar", "explosion_grenade", "explosion_small", "Explosion_vehicle_big", "ImpactFX" }) foreach (var at in new[] { 0.08f, 0.4f, 1.5f, 5f })
            {
                bool hit = nm == "ImpactFX"; if (hit && at > 1) continue; float Run(float fog, float st, out float[] img) { BlastCore.Stack = st; var c = new BlastCore(); c.Seed(8); float dist, aim; if (hit) { c.Hit(Strike.All[nm], Surface.Soil, Vector3.Zero, Vector3.UnitY, Soil, 0, 12, 1); dist = 6; aim = 0.8f; } else { var p = Profile.All[nm]; dist = MathF.Max(p.Column * 1.9f, p.Radius * 3.2f); aim = p.Column * 0.42f; c.Spawn(p, p.Style == Style.Vehicle ? new Vector3(0, 1.6f, 0) : Vector3.Zero, p.Clods > 0, Soil, 0, dist); } FogC = fog; Draw(c, dist, aim, at); img = (float[])fb.Clone(); return dist; }
                Run(1, 1, out var full); Run(0, 1, out _); { var c = new BlastCore(); } string res = "";
                foreach (var st in stacks) { Run(left, st, out var got); FogC = left; var bare = new BlastCore(); var pp = hit ? null : Profile.All[nm]; Draw(bare, hit ? 6 : MathF.Max(pp.Column * 1.9f, pp.Radius * 3.2f), hit ? 0.8f : pp.Column * 0.42f, at); double g = 0, w = 0; for (int i = 0; i < got.Length; i++) { float fc = i % 3 == 0 ? FogCol.X : i % 3 == 1 ? FogCol.Y : FogCol.Z; float want = fc + (MathF.Min(full[i], 1.5f) - fc) * left - fb[i], have = got[i] - fb[i]; g += have * want; w += want * want; } res += $"  {g / Math.Max(1e-9, w):0.00}"; }
                Console.WriteLine($"{nm,-22} {at,4:0.00} s{res}");
            }
            BlastCore.Stack = 2;
        }
        else if (mode == "types")
        {
            // types <effect> <times,comma separated> <seeds> : several runs of one effect, one row per run
            var nm = a[3]; var times = Array.ConvertAll(a[4].Split(','), float.Parse); int rows = int.Parse(a[5]); var c = new BlastCore(); c.Seed(8); W = 1960 / times.Length; H = W * 4 / 5; var sheet = new byte[W * times.Length * H * rows * 4]; Ground = new(0.16f, 0.15f, 0.10f);
            for (int n = 0; n < rows; n++)
            {
                c.Clear(); bool body = Strike.All.TryGetValue(nm, out var k) && k.Surface == Surface.Flesh; float dist, aim; if (body) { c.Hit(k, Surface.Flesh, new(-0.3f, 1.3f, 0), Vector3.Normalize(new(0.8f, 0.1f, -0.5f)), Soil, 0, 5, 1); dist = 2.2f; aim = 1.45f; } else { var p = Profile.All[nm]; dist = MathF.Max(p.Column * 1.9f, p.Radius * 3.2f); aim = MathF.Max(p.Column * 0.42f, p.Radius * 0.7f); if (p.Style == Style.Vehicle) { dist = 11; aim = 2.6f; } c.Spawn(p, p.Style == Style.Vehicle ? new Vector3(0, 1.6f, 0) : Vector3.Zero, p.Clods > 0, Soil, 0, dist); }
                for (int t = 0; t < times.Length; t++) { Draw(c, dist, aim, times[t]); Copy(sheet, W * times.Length, t * W, n * H); }
            }
            Png.Save(outp, sheet, W * times.Length, H * rows);
        }
        else if (mode == "armour")
        {
            // armour <times> <distance> <power> [he] : shells striking the side of a dark box the size of a tank, one row per seed
            var times = Array.ConvertAll(a[3].Split(','), float.Parse); float far = float.Parse(a[4]), pw = float.Parse(a[5]); Slab = true; W = 1920 / times.Length; H = W * 3 / 4; var sheet = new byte[W * times.Length * H * 3 * 4]; Ground = new(0.16f, 0.15f, 0.10f);
            for (int n = 0; n < 3; n++) { var c = new BlastCore(); c.Seed(n + 3); if (a.Length > 6 && a[6] == "he") c.Smash(new(0.4f, 1.6f, 0), Vector3.Normalize(new(0.1f * n, 0.25f, -1)), pw, 0, 0, far); else c.Armour(new(0.4f, 1.6f, 0), Vector3.Normalize(new(0.1f * n, 0.25f, -1)), pw, 0, 0, far); for (int t = 0; t < times.Length; t++) { Draw(c, far, 1.5f, times[t]); Copy(sheet, W * times.Length, t * W, n * H); } }
            Png.Save(outp, sheet, W * times.Length, H * 3);
        }
        else if (mode is "breach" or "breachfilm")
        {
            // breach <effect> <times> <distance> [yaw] [height] [old] : a shell into a house front, one row per seed. breachfilm <effect> <seconds> <distance> <yaw> <height> <seed> [old]
            House = true; Ground = new(0.16f, 0.15f, 0.10f); bool film = mode == "breachfilm", old = a[^1] == "old"; float far = float.Parse(a[5]), hgt = a.Length > 7 ? float.Parse(a[7]) : 5; Yaw = (a.Length > 6 ? float.Parse(a[6]) : 25) / 57.3f; var p = Profile.All[a[3]];
            BlastCore Shot(int seed, float t0) { var c = new BlastCore(); c.Seed(seed); if (old) c.Spawn(p, new(0, hgt, -0.05f), false, Soil, t0, far); else c.Breach(p, new(0, hgt, 0), -Vector3.UnitZ, 0, t0, far); return c; }
            if (film) { W = 960; H = 540; using var fs = File.Create(outp); var buf = new byte[W * H * 4]; var c = Shot(int.Parse(a[8]), 0.4f); for (int i = 0; i < float.Parse(a[4]) * 30; i++) { Draw(c, far, hgt, i / 30f); Copy(buf, W, 0, 0); fs.Write(buf); } return; }
            var times = Array.ConvertAll(a[4].Split(','), float.Parse); W = 1920 / times.Length; H = W * 3 / 4; var sheet = new byte[W * times.Length * H * 3 * 4];
            for (int n = 0; n < 3; n++) { var c = Shot(n + 3, 0); for (int t = 0; t < times.Length; t++) { Draw(c, far, hgt, times[t]); Copy(sheet, W * times.Length, t * W, n * H); } } Png.Save(outp, sheet, W * times.Length, H * 3);
        }
        else if (mode is "hits" or "hitsfilm")
        {
            // hits <seed> <times> : rows of six hits on earth, a wall, wood and water. hitsfilm <seed> : the same in turn, as raw 30 fps frames
            Ground = new(0.13f, 0.125f, 0.07f); W = 960; H = 540; float[] times = mode == "hits" ? Array.ConvertAll(a[4].Split(','), float.Parse) : null; var kinds = new[] { ("ImpactFX", Surface.Soil), ("ImpactFX", Surface.Masonry), ("ImpactFX_wood", Surface.Wood), ("impactFX_water", Surface.Water) };
            using var fs = mode == "hitsfilm" ? File.Create(outp) : null; var buf = new byte[W * H * 4]; var sheet = times == null ? null : new byte[W * times.Length * H * 4 * 4];
            for (int k = 0; k < 4; k++)
            {
                House = k is 1 or 2; var c = new BlastCore(); c.Seed(int.Parse(a[3]) + k); float far = 6.5f;
                for (int i = 0; i < 6; i++) c.Hit(Strike.All[kinds[k].Item1], kinds[k].Item2, new(-3f + i * 1.2f, House ? 1.9f : 0, 0), House ? -Vector3.UnitZ : Vector3.UnitY, Soil, times != null ? 0 : 0.25f + i * 0.12f, far, 1); Yaw = House ? 0.45f : 0;
                if (times != null) for (int t = 0; t < times.Length; t++) { Draw(c, far, House ? 1.8f : 0.8f, times[t]); Copy(sheet, W * times.Length, t * W, k * H); }
                else for (int i = 0; i < 90; i++) { Draw(c, far, House ? 1.8f : 0.8f, i / 30f); Copy(buf, W, 0, 0); fs.Write(buf); }
            }
            if (times != null) Png.Save(outp, sheet, W * times.Length, H * 4);
        }
        else if (mode == "closefilm")
        {
            // closefilm <effect> <distance> <seconds> <seed> : raw 960x540 frames at 30 fps, eye height, for judging punch up close
            float far = float.Parse(a[4]), secs = float.Parse(a[5]); Ground = new(0.16f, 0.15f, 0.10f); W = 960; H = 540; Eye = new(0, 1.7f, 0); using var fs = File.Create(outp); var buf = new byte[W * H * 4];
            var c = new BlastCore(); c.Seed(int.Parse(a[6])); c.Spawn(Profile.All[a[3]], Vector3.Zero, true, Soil, 0.5f, far);
            float bub = Environment.GetEnvironmentVariable("RIPPLE") == "1" ? Profile.All[a[3]].Bubble * 0.5f : 0; // a stand-in for the game's shockwave, which needs the game's shader
            for (int i = 0; i < secs * 30; i++) { float t = i / 30f - 0.5f; RipR = bub * (0.55f + 0.45f * MathF.Sqrt(Math.Clamp(t / 0.35f, 0, 1))); RipA = bub > 0 && t >= 0 && t < 0.35f ? 1 - t / 0.35f : 0; RipC = new Vector3(0, Profile.All[a[3]].Radius * 0.3f, 0); Draw(c, far, far * 0.22f, i / 30f); Copy(buf, W, 0, 0); fs.Write(buf); }
        }
        else if (mode == "film")
        {
            // film : raw 30 fps frames, one close shell for 8 s, then a barrage for 12 s
            Ground = new(0.16f, 0.15f, 0.10f); W = 960; H = 540; using var fs = File.Create(outp); var buf = new byte[W * H * 4]; var c = new BlastCore(); c.Seed(6); c.Spawn(Profile.All["explosion_big"], Vector3.Zero, true, Soil, 0.3f, 48);
            for (int i = 0; i < 240; i++) { Draw(c, 48, 13, i / 30f); Copy(buf, W, 0, 0); fs.Write(buf); }
            c.Clear(); c.Seed(4); var r = new Random(4); for (int i = 0; i < 9; i++) c.Spawn(Profile.All["explosion_big"], new((i * 37 % 7 - 3) * 17f + (float)r.NextDouble() * 8, 0, (float)r.NextDouble() * 50 - 10), true, Soil, 0.4f + i * 0.7f, 90);
            Eye = new(0, 14, 0); for (int i = 0; i < 360; i++) { Draw(c, 92, 13, i / 30f); Copy(buf, W, 0, 0); fs.Write(buf); }
        }
        else if (mode == "barrage")
        {
            // barrage <times> <seed> : seven shells over five seconds, seen from a low hill
            var times = Array.ConvertAll(a[3].Split(','), float.Parse); Ground = new(0.16f, 0.15f, 0.10f); W = 960; H = 400; var sheet = new byte[W * 2 * H * ((times.Length + 1) / 2) * 4]; var c = new BlastCore(); c.Seed(int.Parse(a[4])); var r = new Random(int.Parse(a[4]));
            for (int i = 0; i < 7; i++) c.Spawn(Profile.All["explosion_big"], new((i * 37 % 7 - 3) * 17f + (float)r.NextDouble() * 8, 0, (float)r.NextDouble() * 50 - 10), true, Soil, i * 0.7f, 90);
            Eye = new(0, 14, 0); for (int t = 0; t < times.Length; t++) { Draw(c, 92, 13, times[t]); Copy(sheet, W * 2, t % 2 * W, t / 2 * H); } Png.Save(outp, sheet, W * 2, H * ((times.Length + 1) / 2));
        }
        else if (mode == "close")
        {
            // close <effect> <times> <distance> : large frames, for judging sparks and flames
            var times = Array.ConvertAll(a[4].Split(','), float.Parse); float far = float.Parse(a[5]); W = 1920 / times.Length; H = 560; var sheet = new byte[W * times.Length * H * 4]; Ground = new(0.16f, 0.15f, 0.10f); var c = new BlastCore(); c.Seed(5); var p = Profile.All[a[3]]; bool v = p.Style == Style.Vehicle; c.Spawn(p, v ? new Vector3(0, 1.6f, 0) : Vector3.Zero, p.Clods > 0, Soil, 0, far);
            for (int t = 0; t < times.Length; t++) { Draw(c, far, far * 0.22f, times[t]); Copy(sheet, W * times.Length, t * W, 0); } Png.Save(outp, sheet, W * times.Length, H);
        }
        else if (mode == "spread")
        {
            // spread <effect> : how far the dirt reaches sideways over time. After the blast it should never draw back in.
            W = 420; H = 260; var p = Profile.All[a[3]]; Console.WriteLine(a[3] + ": average distance of the dark dirt from the centre, % of its peak");
            var sum = new double[14]; for (int seed = 1; seed <= 6; seed++) for (int i = 0; i < 14; i++) { var c = new BlastCore(); c.Seed(seed); Draw(c, p.Column * 2.6f, p.Column * 0.3f, 0); var bg = fb; c.Spawn(p, Vector3.Zero, true, Soil, 0, 40); Draw(c, p.Column * 2.6f, p.Column * 0.3f, 0.3f * (i + 1)); double w = 0, r = 0; for (int y = 0; y < H * 3 / 5; y++) for (int x = 0; x < W; x++) { int o = (x + y * W) * 3; double d = Math.Max(0, bg[o + 2] - fb[o + 2]); w += d; r += d * Math.Abs(x - W / 2); } sum[i] += r / Math.Max(1e-6, w); }
            double best = 0; foreach (var v in sum) best = Math.Max(best, v); Console.WriteLine("  " + string.Join(" ", System.Linq.Enumerable.Select(sum, (v, i) => $"{0.3 * (i + 1):0.0}s:{v / best * 100:0}")));
        }
        else if (mode == "cliff")
        {
            // The same three blasts on a hillside with a cliff edge: before (flat cards) on top, after below.
            Height = (x, z) => { float slope = 6f - 0.35f * (x + 18) ; float edge = Math.Clamp((x - 13f - 1.5f * MathF.Sin(z * 0.2f)) / 1.2f, 0, 1); return slope - edge * 22f + 0.7f * Noise.Fbm(x * 0.12f, 1, z * 0.12f, 3); };
            W = 1280; H = 460; var sheet = new byte[W * H * 2 * 4]; Ground = new(0.16f, 0.16f, 0.09f);
            for (int after = 0; after < 2; after++)
            {
                var c = new BlastCore { SoftEdges = after == 1 }; c.Seed(6); Soften = after == 1;
                foreach (var (n, x, z, t0) in new[] { ("explosion_big", -16f, 0f, 1.35f), ("explosion_medium", 12f, 0f, 1.5f), ("explosion_mortar", 1f, -4f, 1.1f) })
                { float y = Height(x, z); var p = Profile.All[n]; float r = p.Column * 0.62f; c.Spawn(p, new(x, y, z), true, Soil, t0, 40, after == 1 ? new Land(r, (dx, dz) => Height(x + dx, z + dz) - y) : null); }
                Eye = new(0, Height(0, -52) + 5f, 0); Draw(c, 52, 9f, 2f); Copy(sheet, W, 0, after * H);
            }
            Png.Save(outp, sheet, W, H * 2);
        }
        else if (mode == "smooth")
        {
            // How evenly does the picture change at 60 fps? Compares the old frame switching with the new motion blending.
            W = 200; H = 260;
            foreach (bool on in new[] { false, true }) foreach (string n in new[] { "explosion_mortar", "explosion_big" })
            {
                var c = new BlastCore { Smoothing = on }; c.Seed(3); var p = Profile.All[n]; c.Spawn(p, Vector3.Zero, true, Soil, 0, 40); float[] prev = null; var d = new System.Collections.Generic.List<double>();
                for (int f = 0; f < 120; f++) { Draw(c, p.Column * 1.9f, p.Column * 0.5f, 1.5f + f / 60f); if (prev != null) { double s = 0; for (int i = 0; i < fb.Length; i++) s += Math.Abs(fb[i] - prev[i]); d.Add(s); } prev = fb; }
                // stutter = how far each step strays from the steps around it, so the blast's natural slowing does not count
                double mean = 0, st = 0, big = 0; int cnt = 0; foreach (var v in d) mean += v / d.Count;
                for (int f = 4; f < d.Count - 4; f++) { double loc = 0; for (int q = -4; q <= 4; q++) loc += d[f + q] / 9; double e = Math.Abs(d[f] - loc) / loc; st += e; big = Math.Max(big, e); cnt++; }
                Console.WriteLine($"{(on ? "new" : "old")} {n}: average change per step {mean:0}, stutter {st / cnt * 100:0}%, worst {big * 100:0}%");
                if (a.Length > 3) Console.WriteLine("   " + string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(d, 60), v => v.ToString("0"))));
            }
        }
        else if (mode == "burst")
        {
            using var fs = File.Create(outp); var c = new BlastCore(); c.Seed(9); var rnd = new Random(4); var buf = new byte[W * H * 4]; float next = 0.4f; int shot = 0;
            for (int f = 0; f < 30 * 8; f++)
            {
                float now = f / 30f;
                while (next <= now && shot < 38) { bool cannon = shot >= 32; float x = cannon ? -5 + (shot - 32) * 2f : -5 + shot % 16 * 0.65f, z = (cannon ? 7 : shot < 16 ? 0 : 3.5f) + (float)rnd.NextDouble() * 1.2f; c.Hit(Strike.All[cannon ? "impactFX_water" : "ImpactFX"], cannon ? Surface.Water : Surface.Soil, new(x, 0, z), Vector3.UnitY, Soil, next, 11, 1); shot++; next += cannon ? 0.28f : shot == 16 ? 0.7f : 0.085f; }
                Draw(c, 11, 1.5f, now); Copy(buf, W, 0, 0); fs.Write(buf);
            }
        }
        else if (mode == "sheet")
        {
            string[] names = { "explosion_mortar", "explosion_medium", "explosion_big" }; float[] times = { 0.08f, 0.25f, 0.5f, 1.2f, 2.5f, 5f };
            W = 320; H = 270; var sheet = new byte[W * times.Length * H * names.Length * 4];
            for (int n = 0; n < names.Length; n++) { var p = Profile.All[names[n]]; var c = new BlastCore(); c.Seed(n + 3); float dist = p.Column * 2.2f; c.Spawn(p, Vector3.Zero, true, Soil, 0, dist);
                for (int t = 0; t < times.Length; t++) { Draw(c, dist, p.Column * 0.42f, times[t]); Copy(sheet, W * times.Length, t * W, n * H); } }
            Png.Save(outp, sheet, W * times.Length, H * names.Length);
        }
        else
        {
            using var fs = File.Create(outp); var c = new BlastCore(); c.Seed(7); var soil = Soil;
            (float t, string n, Vector3 p)[] ev = { (0.5f, "explosion_mortar", new(-9, 0, 10)), (2.1f, "explosion_mortar", new(7, 0, 18)), (3.3f, "explosion_mortar", new(-1, 0, 4)), (5.4f, "explosion_big", new(-12, 0, 30)), (7.0f, "explosion_medium", new(12, 0, 8)), (8.4f, "explosion_mortar", new(-13, 0, 22)), (9.2f, "Explosion_vehicle_big", new(10, 0, 6)) };
            int next = 0; var buf = new byte[W * H * 4];
            for (int f = 0; f < 30 * 14; f++) { float now = f / 30f; while (next < ev.Length && ev[next].t <= now) { c.Spawn(Profile.All[ev[next].n], ev[next].p, true, soil, now, 40); next++; } Draw(c, 42, 9f, now); Copy(buf, W, 0, 0); fs.Write(buf); }
        }
    }
    static byte[][] Art() { byte[][] r; if (Environment.GetEnvironmentVariable("NOART") == "1") r = new byte[2][]; else { r = GameArt.Load(Bundles, GameArt.Bundles, GameArt.Flames, out var bad); if (bad != null) { Console.WriteLine("game flames: " + bad); r = new byte[2][]; } } var pl = Plume(ref r); if (pl == null && r[0] == null) return null; BlastCore.UseArt(r, pl); return r; }
    static byte[] Plume(ref byte[][] r) { var f = Environment.GetEnvironmentVariable("NOPLUME") == "1" ? null : "plugin/assets/plume.bin"; if (f == null) return null; using var z = new System.IO.Compression.ZLibStream(System.IO.File.OpenRead(f), System.IO.Compression.CompressionMode.Decompress); using var ms = new System.IO.MemoryStream(); z.CopyTo(ms); var b = ms.ToArray(); int tail = 64 * 81 * 8 + 64 * 8, one = (b.Length - tail) / 2; r = new[] { r[0], r[1], b.AsSpan(0, one).ToArray(), b.AsSpan(one, one).ToArray() }; return b.AsSpan(one * 2).ToArray(); }
    static void LoadFlow(string dir) { using var f = File.OpenRead(Path.Combine(dir, "flow.bin")); BlastCore.LoadFlow(f); }

    // Every profile, many seeds and frame times: no invalid numbers, valid alpha, everything expires, budget holds.
    static void SelfTest()
    {
        long verts = 0, bad = 0; int peak = 0, left = 0; double worst = 0;
        foreach (var kv in Profile.All) for (int seed = 0; seed < 40; seed++)
        {
            var c = new BlastCore(); c.Seed(seed); bool g = seed % 3 != 0; float t0 = seed * 137.31f;
            c.Spawn(kv.Value, new Vector3(3, 12, -5), g, new Vector3(0.3f, 0.2f, 0.1f), t0, 30);
            for (float t = 0; t < 60; t += 0.0166f + seed * 0.0007f) { c.Build(new Vector3(0, 13, -30 + seed), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, t0 + t, Vector3.One, 0.001f);
                for (int i = 0; i < c.QuadCount * 4; i++) { var v = c.Vertices[i]; verts++; float s = v.P.X + v.P.Y + v.P.Z + v.UV.X + v.UV.Y + v.C.X + v.C.Y + v.C.Z + v.C.W; if (!float.IsFinite(s) || v.C.W < 0 || v.C.W > 1.0001f || v.UV.X < 0 || v.UV.X > 1 || v.UV.Y < 0 || v.UV.Y > 1) bad++; }
                peak = Math.Max(peak, c.QuadCount); if (c.ParticleCount == 0) break; }
            left += c.ParticleCount;
        }
        foreach (var kv in Strike.All) foreach (Surface on in Enum.GetValues(typeof(Surface))) for (int seed = 0; seed < 30; seed++)
        {
            var c = new BlastCore(); c.Seed(seed); var r = new Random(seed); var nrm = seed == 0 ? Vector3.UnitY : seed == 1 ? -Vector3.UnitY : seed == 2 ? Vector3.UnitX : seed == 3 ? -Vector3.UnitZ : Vector3.Normalize(new((float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.4f, (float)r.NextDouble() - 0.5f));
            c.Hit(kv.Value, on, new Vector3(1, 2, 3), nrm, new Vector3(0.3f, 0.2f, 0.1f), 55.5f, 10, 1);
            for (float t = 0; t < 30; t += 0.0166f) { c.Build(new Vector3(1, 2, -6 + seed * 0.3f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 55.5f + t, Vector3.One, 0.001f); for (int i = 0; i < c.QuadCount * 4; i++) { var v = c.Vertices[i]; verts++; float s = v.P.X + v.P.Y + v.P.Z + v.UV.X + v.UV.Y + v.C.X + v.C.Y + v.C.Z + v.C.W; if (!float.IsFinite(s) || v.C.W < 0 || v.C.W > 1.0001f || v.UV.X < 0 || v.UV.X > 1 || v.UV.Y < 0 || v.UV.Y > 1) bad++; } if (c.ParticleCount == 0) break; }
            left += c.ParticleCount;
        }
        for (int seed = 0; seed < 300; seed++)
        {
            var c = new BlastCore(); c.Seed(seed); var r = new Random(seed); var nrm = seed == 0 ? Vector3.UnitY : seed == 1 ? -Vector3.UnitY : Vector3.Normalize(new((float)r.NextDouble() - 0.5f, (float)r.NextDouble() - 0.4f, (float)r.NextDouble() - 0.5f)); if (seed >= 120) { var pn = new[] { "explosion_small", "explosion_mortar", "explosion_medium", "explosion_big", "explosion_huge", "explosion_ap" }[seed % 6]; c.Breach(Profile.All[pn], new Vector3(1, 2, 3), nrm, seed % 4 == 0 ? 2 : seed % 4 == 1 ? 0 : -20, 55.5f, (seed - 120) * 2); } else if (seed < 60) c.Armour(new Vector3(1, 2, 3), nrm, seed % 2 == 0 ? 1 : 0.45f, 0, 55.5f, seed * 8); else c.Smash(new Vector3(1, 2, 3), nrm, seed % 3 == 0 ? 1 : seed % 3 == 1 ? 2.2f : 3f, 0, 55.5f, (seed - 60) * 6);
            for (float t = 0; t < 30; t += 0.0166f) { c.Build(new Vector3(1, 2, -6), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 55.5f + t, Vector3.One, 0.001f); for (int i = 0; i < c.QuadCount * 4; i++) { var v = c.Vertices[i]; verts++; float s = v.P.X + v.P.Y + v.P.Z + v.UV.X + v.UV.Y + v.C.X + v.C.Y + v.C.Z + v.C.W; if (!float.IsFinite(s) || v.C.W < 0 || v.C.W > 1.0001f || v.UV.X < 0 || v.UV.X > 1 || v.UV.Y < 0 || v.UV.Y > 1) bad++; } if (c.ParticleCount == 0) break; } left += c.ParticleCount;
        }
        // fog: linear fog must hide everything past its end and nothing before its start; squared and plain must match their formulas
        { string res = ""; foreach (var (mode, density, far) in new[] { (Haze.Linear, 1f, 90f), (Haze.Linear, 1f, 150f), (Haze.Linear, 1f, 230f), (Haze.Exponential, 0.005f, 200f), (Haze.Squared, 0.005f, 200f), (Haze.Linear, 0f, 230f) }) { var c = new BlastCore { Fog = mode, FogStart = 100, FogEnd = 200 }; c.Seed(2); c.Hit(Strike.All["ImpactFX"], Surface.Soil, new(0, 0, far), Vector3.UnitY, Soil, 0, 10, 1); c.Build(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.2f, Vector3.One, 0); float full = 0, seen = 0; for (int i = 0; i < c.QuadCount * 4; i++) full = MathF.Max(full, c.Vertices[i].C.W); c.Build(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.2f, Vector3.One, density); for (int i = 0; i < c.QuadCount * 4; i++) seen = MathF.Max(seen, c.Vertices[i].C.W); res += $" {mode}@{far}m {seen / full:0.00};"; } Console.WriteLine("fog 100-200 m or 0.005, share still visible (expect 1.00 0.50 0.00 0.37 0.37 1.00):" + res); }
        { string res = ""; foreach (var (far, lim, fall, eye) in new[] { (75f, 100f, 0f, 0f), (90f, 100f, 0f, 0f), (99.9f, 100f, 0f, 0f), (120f, 100f, 0f, 0f), (120f, 0f, 0f, 0f), (150f, 0f, 0.05f, 0f), (150f, 0f, 0.05f, 40f), (300f, 0f, 0.05f, 40f) }) { var c = new BlastCore { Fog = Haze.Linear, FogStart = 100, FogEnd = 200, FogLimit = lim, FogFall = fall }; if (lim > 0) { c.FogStart = 1000; c.FogEnd = 2000; } BlastCore.Stack = 1; c.Seed(2); c.Hit(Strike.All["ImpactFX"], Surface.Soil, new(0, eye, far), Vector3.UnitY, Soil, 0, 10, 1); var cam = new Vector3(0, eye, 0); float Max(float d) { c.Build(cam, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.2f, Vector3.One, d); float m = 0; for (int i = 0; i < c.QuadCount * 4; i++) m = MathF.Max(m, c.Vertices[i].C.W); return m; } float full = Max(0); res += $" {Max(1) / full:0.00}"; } BlastCore.Stack = 2; Console.WriteLine("vision limit 100 m at 75, 90, 99.9, 120 m, none; then height fog at 0 m, 40 m up, 40 m up at 300 m (expect 1.00 0.50 0.00 0.00 0.80 ~0.5 1.00 1.00):" + res); }
        var b = new BlastCore(); int q = 0; var sw = new System.Diagnostics.Stopwatch(); double sum = 0; int n = 0;
        for (int f = 0; f < 1200; f++) { float now = f / 60f; if (f % 15 == 0) b.Spawn(Profile.All["explosion_big"], new Vector3(f % 70 - 35, 0, 30 + f % 50), true, Vector3.One * 0.2f, now, 50); if (f % 2 == 0) b.Hit(Strike.All["ImpactFX"], Surface.Soil, new Vector3(f % 40 - 20, 0, 10 + f % 23), Vector3.UnitY, Vector3.One * 0.2f, now, 20, 1); sw.Restart(); b.Build(new Vector3(0, 2, 0), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, now, Vector3.One, 0); double ms = sw.Elapsed.TotalMilliseconds; if (f > 300) { sum += ms; n++; worst = Math.Max(worst, ms); } q = Math.Max(q, b.QuadCount); }
        Console.WriteLine($"vertices checked {verts}, invalid {bad}, particles never expiring {left}, peak quads for one blast {peak}");
        Console.WriteLine($"firefight with 4 heavy shells and 30 bullet impacts per second: peak quads {q}/{BlastCore.MaxQuads}, CPU avg {sum / n:0.00} ms, worst {worst:0.00} ms");
    }
    static void OrderTest()
    {
        var r = new Random(1); int wrong = 0, checks = 0; var lay = new Layers();
        for (int round = 0; round < 4000; round++)
        {
            var clouds = new System.Collections.Generic.List<float>(); for (int i = r.Next(0, 8); i > 0; i--) clouds.Add(2 + (float)r.NextDouble() * 150); lay.Cut(clouds);
            var g = new (float d, int s)[60]; for (int i = 0; i < g.Length; i++) { var x = new Group { Distance = (float)r.NextDouble() * 300, Count = 1, Soft = (Soft)r.Next(4) }; g[i] = (x.Distance, lay.Slot(x)); }
            foreach (var (d, s) in g) { float sd = lay.SortDistance(s); for (int i = 0; i < Math.Min(clouds.Count, 7); i++) { checks++; if (sd > clouds[i] != d > clouds[i]) wrong++; } }
        }
        Console.WriteLine($"draw order against smoke clouds: {checks} checks, {wrong} wrong");
    }
    static void Battle()
    {
        // A minute of heavy fighting spread all around the player, as in a large mission: 3 shells, 2 mortars, 1 grenade and 60 bullet hits a second.
        var c = new BlastCore { ViewX = 1.03f, ViewY = 0.58f }; var r = new Random(3); var sw = new System.Diagnostics.Stopwatch(); var ms = new System.Collections.Generic.List<double>(); double spawn = 0, cover = 0; int peak = 0; long quads = 0;
        Vector3 Spot(float lo, float hi) { float a = (float)r.NextDouble() * 6.283f, d = lo + (hi - lo) * (float)r.NextDouble(); return new(MathF.Cos(a) * d, 0, MathF.Sin(a) * d); }
        for (int f = 0; f < 3600; f++)
        {
            float now = f / 60f; sw.Restart();
            if (f % 20 == 0) { var p = Spot(25, 250); c.Spawn(Profile.All[f % 40 == 0 ? "explosion_big" : "explosion_medium"], p, true, Soil, now, p.Length()); }
            if (f % 30 == 0) { var p = Spot(20, 200); c.Spawn(Profile.All["explosion_mortar"], p, true, Soil, now, p.Length()); } if (f % 240 == 0) { var p = Spot(15, 150); p.Y = 1.6f; c.Spawn(Profile.All[f % 480 == 0 ? "vehicle_fuel" : "vehicle_engine"], p, false, Soil, now, p.Length(), null, new Anchor { Offset = new Vector3(2, 0, 1) }); } if (f % 600 == 0) { var p = Spot(40, 150); c.Spawn(Profile.All["plane_crash"], p, true, Soil, now, p.Length()); } if (f % 60 == 0) { var p = Spot(10, 60); c.Spawn(Profile.All["explosion_grenade"], p, true, Soil, now, p.Length()); }
            { var p = Spot(3, 220); c.Hit(Strike.All["ImpactFX"], Surface.Soil, p, Vector3.UnitY, Soil, now, p.Length(), 1); }
            spawn += sw.Elapsed.TotalMilliseconds; float yaw = now * 0.3f; var fwd = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)); var right = new Vector3(fwd.Z, 0, -fwd.X);
            sw.Restart(); c.Build(new(0, 1.7f, 0), right, Vector3.UnitY, fwd, now, Vector3.One, 0.001f); double t = sw.Elapsed.TotalMilliseconds; if (f > 600) { ms.Add(t); quads += c.QuadCount; cover += c.Coverage; } peak = Math.Max(peak, c.QuadCount);
        }
        ms.Sort(); double sum = 0; foreach (var t in ms) sum += t; Console.WriteLine($"large battle: CPU avg {sum / ms.Count:0.00} ms, 99th percentile {ms[(int)(ms.Count * 0.99)]:0.00} ms, spawning {spawn / 3600:0.000} ms, quads avg {quads / ms.Count} peak {peak}, smoke cover avg {cover / ms.Count:0.0} screens");
    }
    static void Copy(byte[] dst, int dw, int ox, int oy)
    {
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int s = (x + y * W) * 3, o = (ox + x + (oy + y) * dw) * 4; for (int k = 0; k < 3; k++) { float v = fb[s + k]; v = v < 0.6f ? v : 0.6f + 0.4f * (1 - MathF.Exp(-(v - 0.6f) * 1.5f)); dst[o + k] = (byte)(255 * MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f)); } dst[o + 3] = 255; }
    }
    static float FogC = -1; static readonly Vector3 FogCol = new(0.42f, 0.45f, 0.47f); // share of the scene left by the fog, the same over the whole picture
    static Vector3 RipC; static float RipR, RipA;
    static void Draw(BlastCore c, float dist, float aimY, float now)
    {
        var cam = new Vector3(Eye.X - dist * MathF.Sin(Yaw), Eye.Y, -dist * MathF.Cos(Yaw)); var fwd = Vector3.Normalize(new Vector3(dist * MathF.Sin(Yaw), aimY - cam.Y, dist * MathF.Cos(Yaw))); var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, fwd)); var up = Vector3.Cross(fwd, right);
        float foc = H / 2f / MathF.Tan(0.42f); fb = new float[W * H * 3]; zb = new float[W * H]; bool hills = Height(-16, 0) != 0;
        Parallel.For(0, H, y => { for (int x = 0; x < W; x++) { var d = Vector3.Normalize(fwd * foc + right * (x - W / 2f) + up * (H / 2f - y)); Vector3 col;
            float hit = -1; if (!hills) { if (d.Y < 0) hit = cam.Y / -d.Y; } else { float pt = 0; for (float t = 0.5f; t < 400; t += 0.15f + t * 0.012f) { var q = cam + d * t; if (q.Y < Height(q.X, q.Z)) { float a = pt, b = t; for (int k = 0; k < 8; k++) { float m = (a + b) / 2; var r = cam + d * m; if (r.Y < Height(r.X, r.Z)) b = m; else a = m; } hit = b; break; } pt = t; } }
            if (hit < 0) { col = Vector3.Lerp(new Vector3(0.55f, 0.62f, 0.68f), new Vector3(0.10f, 0.22f, 0.52f), MathF.Min(1, MathF.Max(0, d.Y) * 2.2f)); zb[x + y * W] = 1e9f; }
            else { var g = cam + d * hit; float n = Noise.Fbm(g.X * 0.6f, g.Y * (hills ? 0.6f : 0) + 3, g.Z * 0.6f, 4) * 0.5f + 0.8f; if (hills) n *= 0.55f + 0.6f * Math.Clamp((Height(g.X + 0.4f, g.Z) - Height(g.X - 0.4f, g.Z)) * -0.5f + 0.6f, 0, 1); col = Vector3.Lerp(Ground * n, new Vector3(0.50f, 0.56f, 0.60f), 1 - MathF.Exp(-hit / 260f)); zb[x + y * W] = Vector3.Dot(d * hit, fwd); }
            if (House) { float th = -cam.Z / d.Z; var g = cam + d * th; if (d.Z > 1e-5f && th > 0 && MathF.Abs(g.X) < 9 && g.Y > 0 && g.Y < 10) { float wx = MathF.Abs((g.X + 90) % 3.6f - 1.8f), wy = (g.Y + 0.1f) % 3.3f; bool win = wx < 0.5f && wy > 1.1f && wy < 2.6f; float sp = Noise.Fbm(g.X * 1.5f, g.Y * 1.5f, 5, 4) * 0.35f + 0.85f; col = win ? new Vector3(0.03f, 0.035f, 0.04f) : new Vector3(0.36f, 0.31f, 0.24f) * sp * (wy < 0.12f ? 0.75f : 1); zb[x + y * W] = Vector3.Dot(d * th, fwd); } }
            if (Slab) { float s0 = 0, s1 = 1e9f; int ax = 0; Vector3 lo = new(-2.6f, 0.5f, 0.02f), hi = new(2.6f, 2.3f, 3); for (int k = 0; k < 3; k++) { float p = k == 0 ? cam.X : k == 1 ? cam.Y : cam.Z, q = k == 0 ? d.X : k == 1 ? d.Y : d.Z, l = k == 0 ? lo.X : k == 1 ? lo.Y : lo.Z, h = k == 0 ? hi.X : k == 1 ? hi.Y : hi.Z; if (MathF.Abs(q) < 1e-6f) q = 1e-6f; float u = (l - p) / q, w = (h - p) / q; if (u > w) (u, w) = (w, u); if (u > s0) { s0 = u; ax = k; } s1 = MathF.Min(s1, w); } if (s0 < s1 && s0 > 0) { col = new Vector3(0.075f, 0.08f, 0.055f) * (ax == 1 ? 1.8f : 1); zb[x + y * W] = Vector3.Dot(d * s0, fwd); } }
            int o = (x + y * W) * 3; fb[o] = col.X; fb[o + 1] = col.Y; fb[o + 2] = col.Z; } });
        if (RipA > 0) { var rc = RipC - cam; float z = Vector3.Dot(rc, fwd); if (z > 0.5f) { float cx = W / 2f + Vector3.Dot(rc, right) / z * foc, cy = H / 2f - Vector3.Dot(rc, up) / z * foc, rs = RipR / z * foc, amp = 0.02f * W * 0.5f * RipA; var src = (float[])fb.Clone();
            Parallel.For(0, H, y => { for (int x = 0; x < W; x++) { float dx = x - cx, dy = y - cy, r = MathF.Sqrt(dx * dx + dy * dy), u = r / rs; if (u >= 1 || r < 1) continue; float k = amp * MathF.Pow(MathF.Sin(MathF.PI * u), 3); int sx = Math.Clamp((int)(x - dx / r * k), 0, W - 1), sy = Math.Clamp((int)(y - dy / r * k), 0, H - 1); float rim = 1 + 0.35f * RipA * MathF.Exp(-MathF.Pow((u - 0.93f) / 0.05f, 2)); for (int ch = 0; ch < 3; ch++) fb[(x + y * W) * 3 + ch] = src[(sx + sy * W) * 3 + ch] * rim; } }); } }
        if (FogC >= 0) { for (int i = 0; i < W * H; i++) { fb[i * 3] = FogCol.X + (fb[i * 3] - FogCol.X) * FogC; fb[i * 3 + 1] = FogCol.Y + (fb[i * 3 + 1] - FogCol.Y) * FogC; fb[i * 3 + 2] = FogCol.Z + (fb[i * 3 + 2] - FogCol.Z) * FogC; } c.Fog = Haze.Linear; c.FogEnd = 1e6f; c.FogStart = 1e6f - 1e6f / MathF.Max(1e-3f, FogC); }
        c.Build(cam, right, up, fwd, now, new Vector3(0.95f, 0.93f, 0.88f), FogC >= 0 ? 1 : 0.0012f);
        for (int gi = 0; gi < c.GroupCount; gi++) { var grp = c.Groups[gi]; float inv = !Soften || grp.Soft == Soft.Hard ? 1e6f : grp.Soft == Soft.Large ? 0.4f : grp.Soft == Soft.Medium ? 1.2f : 5f; for (int q = grp.Start; q < grp.Start + grp.Count; q++) { Tri(c.Vertices[q * 4], c.Vertices[q * 4 + 1], c.Vertices[q * 4 + 2], inv); Tri(c.Vertices[q * 4], c.Vertices[q * 4 + 2], c.Vertices[q * 4 + 3], inv); } }
        void Tri(Vertex a, Vertex b, Vertex d, float inv)
        {
            Vector3 S(Vertex v) { var r = v.P - cam; float z = Vector3.Dot(r, fwd); return new Vector3(W / 2f + Vector3.Dot(r, right) / z * foc, H / 2f - Vector3.Dot(r, up) / z * foc, z); }
            var A = S(a); var B = S(b); var C = S(d); if (A.Z < 0.1f || B.Z < 0.1f || C.Z < 0.1f) return;
            float ar = (B.X - A.X) * (C.Y - A.Y) - (C.X - A.X) * (B.Y - A.Y); if (MathF.Abs(ar) < 1e-6f) return;
            int x0 = Math.Max(0, (int)MathF.Min(A.X, MathF.Min(B.X, C.X))), x1 = Math.Min(W - 1, (int)MathF.Max(A.X, MathF.Max(B.X, C.X)) + 1), y0 = Math.Max(0, (int)MathF.Min(A.Y, MathF.Min(B.Y, C.Y))), y1 = Math.Min(H - 1, (int)MathF.Max(A.Y, MathF.Max(B.Y, C.Y)) + 1);
            if (y1 < y0) return;
            Parallel.For(y0, y1 + 1, y => { for (int x = x0; x <= x1; x++) { float X = x + 0.5f, Y = y + 0.5f;
                float w1 = ((X - A.X) * (C.Y - A.Y) - (C.X - A.X) * (Y - A.Y)) / ar, w2 = ((B.X - A.X) * (Y - A.Y) - (X - A.X) * (B.Y - A.Y)) / ar, w0 = 1 - w1 - w2;
                if (w0 < 0 || w1 < 0 || w2 < 0 || (w1 == 0 && ar < 0)) continue;
                var wp = A.Z * w0 + B.Z * w1 + C.Z * w2; float gap = zb[x + y * W] - wp; if (gap <= 0) continue; float fade = MathF.Min(1, gap * inv); fade *= fade;
                var uv = a.UV * w0 + b.UV * w1 + d.UV * w2; var col = a.C * w0 + b.C * w1 + d.C * w2;
                float u = uv.X * TW - 0.5f, v = (1 - uv.Y) * TH - 0.5f; int i = Math.Clamp((int)u, 0, TW - 2), j = Math.Clamp((int)v, 0, TH - 2); float fx = u - i, fy = v - j; int o = (i + j * TW) * 4;
                float X1(int q, int k) => k == 3 ? tex[q + 3] / 255f : Lin[tex[q + k]]; float T(int k) => (X1(o, k) * (1 - fx) + X1(o + 4, k) * fx) * (1 - fy) + (X1(o + TW * 4, k) * (1 - fx) + X1(o + TW * 4 + 4, k) * fx) * fy;
                float cov = col.W * fade, al = Math.Clamp(T(3) * cov, 0, 1); int f = (x + y * W) * 3; fb[f] = fb[f] * (1 - al) + T(0) * col.X * cov; fb[f + 1] = fb[f + 1] * (1 - al) + T(1) * col.Y * cov; fb[f + 2] = fb[f + 2] * (1 - al) + T(2) * col.Z * cov; } });
        }
    }
}
