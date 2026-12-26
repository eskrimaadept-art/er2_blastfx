using System; using System.Collections.Generic; using System.Diagnostics; using System.Numerics; using BlastFX;
// Same battles for any version of the core: CPU time per frame, geometry, and how many layers the graphics card paints per pixel.
static class Bench
{
    const int W = 160, H = 90; static readonly Vector3 Soil = new(0.262f, 0.188f, 0.127f);
    static void Main(string[] a)
    {
        using (var f = System.IO.File.OpenRead(a[0])) BlastCore.LoadFlow(f);
#if ART
        var art = GameArt.Load(@"C:\Games\Steam\steamapps\common\Easy Red 2\Easy Red 2_Data\StreamingAssets\CorvoBundles", GameArt.Bundles, GameArt.Flames, out var bad); if (bad == null) { var pl = Plume(ref art); BlastCore.UseArt(art, pl); } else Console.WriteLine(bad);
#endif
        foreach (var name in new[] { "large battle", "barrage in view", "shell 12 m away", "mortars 25 m away", "five tanks burning", "tank fight, HE as earth", "tank fight, HE on armour", "heavy shells on tanks, as earth", "heavy shells on tanks, on armour", "wall 12-30 m away, a heavy shell every 2 s", "gunfire, 60 hits a second 4-40 m away" }) Run(name);
    }
    static byte[] Plume(ref byte[][] r) { var f = Environment.GetEnvironmentVariable("NOPLUME") == "1" ? null : "plugin/assets/plume.bin"; if (f == null) return null; using var z = new System.IO.Compression.ZLibStream(System.IO.File.OpenRead(f), System.IO.Compression.CompressionMode.Decompress); using var ms = new System.IO.MemoryStream(); z.CopyTo(ms); var b = ms.ToArray(); int tail = 64 * 81 * 8 + 64 * 8, one = (b.Length - tail) / 2; r = new[] { r[0], r[1], b.AsSpan(0, one).ToArray(), b.AsSpan(one, one).ToArray() }; return b.AsSpan(one * 2).ToArray(); }
    static void Run(string name)
    {
        List<double> best = null; double quads = 0, layers = 0, worstLayers = 0, hot = 0; int n = 0, peak = 0;
        for (int pass = 0; pass < 4; pass++)
        {
            var c = new BlastCore { ViewX = 1.03f, ViewY = 0.58f }; c.Seed(5); var r = new Random(3); var ms = new List<double>(); var sw = new Stopwatch(); float F() => (float)r.NextDouble();
            Vector3 Spot(float lo, float hi, float arc = 6.283f) { float a = (F() - 0.5f) * arc, d = lo + (hi - lo) * F(); return new(MathF.Sin(a) * d, 0, MathF.Cos(a) * d); }
            void Go(string e, Vector3 p, float now) { var q = Profile.All[e]; c.Spawn(q, e.Contains("vehicle") ? p + Vector3.UnitY * 1.6f : p, q.Clods > 0 && q.Column > 0, Soil, now, p.Length()); }
            bool turn = name == "large battle"; int frames = turn ? 2400 : 900;
            for (int f = 0; f < frames; f++)
            {
                float now = f / 60f;
                if (turn) { if (f % 40 == 0) Go("explosion_big", Spot(25, 250), now); if (f % 40 == 20) Go("explosion_medium", Spot(25, 250), now); if (f % 30 == 0) Go("explosion_mortar", Spot(20, 200), now); if (f % 60 == 0) Go("explosion_grenade", Spot(10, 60), now); if (f % 240 == 0) Go("Explosion_vehicle_big", Spot(15, 150), now); var p = Spot(3, 220); c.Hit(Strike.All["ImpactFX"], Surface.Soil, p, Vector3.UnitY, Soil, now, p.Length(), 1); }
                else if (name[0] == 'b') { if (f % 15 == 0) Go(f % 30 == 0 ? "explosion_big" : "explosion_mortar", Spot(35, 90, 1.5f), now); }
                else if (name[0] == 's') { if (f % 300 == 0) Go("explosion_big", new(0, 0, 12), now); }
                else if (name[0] == 'h') { if (f % 120 == 0) { var at = new Vector3(-20 + (f / 120 % 6) * 8, 1.2f, 40 + (f / 120 % 3) * 10); if (name.EndsWith("earth")) Go("explosion_big", at with { Y = 0 }, now); else if (_smash != null) _smash.Invoke(c, new object[] { at, Vector3.Normalize(new Vector3(F() - 0.5f, 0.2f, -1)), 2.2f, 0f, now, at.Length(), null }); else return; } }
                else if (name[0] == 't') { if (f % 60 == 0) { var at = new Vector3(-20 + (f / 60 % 6) * 8, 1.2f, 30 + (f / 60 % 3) * 10); if (name.EndsWith("earth")) Go("explosion_medium", at with { Y = 0 }, now); else if (_smash != null) _smash.Invoke(c, new object[] { at, Vector3.Normalize(new Vector3(F() - 0.5f, 0.2f, -1)), 1f, 0f, now, at.Length(), null }); else return; } }
                else if (name[0] == 'g') { var at = Spot(4, 40, 1.8f); c.Hit(Strike.All[f % 8 == 7 ? "impactFX_water" : f % 8 == 6 ? "ImpactFX_wood" : "ImpactFX"], f % 8 == 7 ? Surface.Water : f % 8 == 6 ? Surface.Wood : f % 8 > 3 ? Surface.Masonry : Surface.Soil, at, f % 8 is > 3 and < 7 ? -Vector3.UnitZ : Vector3.UnitY, Soil, now, at.Length(), 1); }
                else if (name[0] == 'w') { if (f % 120 == 0) { var at = new Vector3(-9 + (f / 120 % 4) * 6, 5, 12 + (f / 120 % 4) * 6); if (_breach != null) _breach.Invoke(c, new object[] { Profile.All["explosion_big"], at, -Vector3.UnitZ, 0f, now, at.Length() }); else c.Spawn(Profile.All["explosion_big"], at, false, Soil, now, at.Length()); } }
                else if (name[0] == 'm') { if (f % 60 == 0) Go("explosion_mortar", Spot(22, 28, 1f), now); }
                else if (f == 0) for (int i = 0; i < 5; i++) Go("Explosion_vehicle_big", new(-16 + i * 8, 0, 25), now);
                float yaw = turn ? now * 0.3f : 0; var fwd = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)); var right = new Vector3(fwd.Z, 0, -fwd.X); var eye = new Vector3(0, 1.7f, 0);
                sw.Restart(); c.Build(eye, right, Vector3.UnitY, fwd, now, Vector3.One, 0.001f); double t = sw.Elapsed.TotalMilliseconds; ms.Add(t);
                if (pass == 0) { quads += c.QuadCount; peak = Math.Max(peak, c.QuadCount); n++; if (f % 5 == 0) { var (avg, top) = Paint(c, eye, right, fwd); layers += avg * 5; worstLayers = Math.Max(worstLayers, avg); hot = Math.Max(hot, top); } }
            }
            // keep the fastest time of each frame over the passes, which removes noise from the rest of the machine
            if (best == null) best = ms; else for (int i = 0; i < ms.Count; i++) best[i] = Math.Min(best[i], ms[i]);
        }
        double sum = 0; foreach (var t in best) sum += t; var s = new List<double>(best); s.Sort();
        Console.WriteLine($"{name,-20} CPU {sum / best.Count:0.000} ms (99%: {s[(int)(s.Count * 0.99)]:0.00})   quads {quads / n,5:0} (peak {peak,5})   screen layers avg {layers / n:0.0}, worst frame {worstLayers:0.0}");
    }
    static readonly System.Reflection.MethodInfo _smash = typeof(BlastCore).GetMethod("Smash"); // missing in saved older cores
    static readonly System.Reflection.MethodInfo _breach = typeof(BlastCore).GetMethod("Breach");
    static readonly int[] _px = new int[W * H];
    static (double, double) Paint(BlastCore c, Vector3 eye, Vector3 right, Vector3 fwd)
    {
        Array.Clear(_px, 0, _px.Length); Span<Vector2> q = stackalloc Vector2[4];
        for (int i = 0; i < c.QuadCount; i++)
        {
            bool ok = true; float x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
            for (int k = 0; k < 4; k++) { var d = c.Vertices[i * 4 + k].P - eye; float z = Vector3.Dot(d, fwd); if (z < 0.1f) { ok = false; break; } q[k] = new(W / 2f * (1 + Vector3.Dot(d, right) / z / 1.03f), H / 2f * (1 - d.Y / z / 0.58f)); x0 = MathF.Min(x0, q[k].X); x1 = MathF.Max(x1, q[k].X); y0 = MathF.Min(y0, q[k].Y); y1 = MathF.Max(y1, q[k].Y); }
            if (!ok) continue;
            for (int y = Math.Max(0, (int)y0); y <= Math.Min(H - 1, (int)y1); y++) for (int x = Math.Max(0, (int)x0); x <= Math.Min(W - 1, (int)x1); x++)
            { var p = new Vector2(x + 0.5f, y + 0.5f); int pos = 0, neg = 0; for (int k = 0; k < 4; k++) { var a = q[k]; var b = q[(k + 1) & 3]; float cr = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X); if (cr > 0) pos++; else if (cr < 0) neg++; } if (pos == 0 || neg == 0) _px[x + y * W]++; }
        }
        long sum = 0; int top = 0; foreach (var v in _px) { sum += v; top = Math.Max(top, v); } return (sum / (double)(W * H), top);
    }
}
