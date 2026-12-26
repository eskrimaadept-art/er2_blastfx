using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

static partial class Program
{
    static int Main(string[] a)
    {
        if (a[0] == "atlas") { Atlas.Build(a[1], a[2], a[3]); return 0; }
        if (a[0] == "plume") { Atlas.Plumes(a[1], a[2]); return 0; }
        string dir = a[0], only = a[1]; int n = a.Length > 2 ? int.Parse(a[2]) : 128, cell = a.Length > 3 ? int.Parse(a[3]) : 256;
        Directory.CreateDirectory(dir);
        foreach (var (name, make) in new (string, Func<int, int, Book>)[] { ("plume0", (x, y) => Plume(x, y, 0)), ("plume1", (x, y) => Plume(x, y, 1)), ("fireball", Fireball), ("smoke", Smoke), ("mortar", Mortar), ("artillery", (x, y) => Artillery(x, y, 0)), ("jet0", (x, y) => Jet(x, y, 0)), ("jet1", (x, y) => Jet(x, y, 1)), ("jet2", (x, y) => Jet(x, y, 2)), ("water", Water), ("fireball1", (x, y) => Fireball(x, y, 1)), ("mortar1", (x, y) => Mortar(x, y, 1)), ("mortar2", (x, y) => Mortar(x, y, 2)), ("artillery1", (x, y) => Artillery(x, y, 1)), ("artillery2", (x, y) => Artillery(x, y, 2)), ("grenade0", (x, y) => Grenade(x, y, 0)), ("grenade1", (x, y) => Grenade(x, y, 1)), ("grenade2", (x, y) => Grenade(x, y, 2)) })
        {
            if (only != "all" && !("," + only + ",").Contains("," + name + ",")) continue;
            var t = Stopwatch.StartNew(); make(n, cell).Save(Path.Combine(dir, name)); Console.WriteLine($"{name}: {t.Elapsed.TotalSeconds:0.0}s");
        }
        return 0;
    }
    static Func<float, float> After(float t0, float k) => t => t < t0 ? 0 : (t - t0) * k;
    static float[] Grey(float v) => new[] { v, v, v };

    static (float, float, float) Dir(Random r, float minY)
    {
        while (true) { float x = (float)r.NextDouble() * 2 - 1, y = (float)r.NextDouble() * 2 - 1, z = (float)r.NextDouble() * 2 - 1; float l = MathF.Sqrt(x * x + y * y + z * z); if (l > 1 || l < 0.1f || y / l < minY) continue; return (x / l, y / l, z / l); }
    }

    static Book Fireball(int n, int cell)
    {
        float s = n / 128f; var r = new Random(11); var f = new Fluid(n) { Buoyancy = 0.055f * s, Vorticity = 0.32f, Drag = 0.955f, Cool = 0.968f, CoolLin = 0.004f }; float c = n / 2f, cy = n * 0.36f;
        f.Blob(c, cy, c, 12 * s, 1.3f, 1.2f, 0, 0, 0, 5f * s, 0.9f, 1);
        for (int i = 0; i < 30; i++)
        {
            var (x, y, z) = Dir(r, -0.45f); float d = (9 + 7 * (float)r.NextDouble()) * s, v = (3.2f + 5.2f * (float)r.NextDouble()) * s;
            f.Blob(c + x * d, cy + y * d, c + z * d, (3.5f + 5 * (float)r.NextDouble()) * s, 1.25f, 1.15f, x * v, y * v, z * v, 1.5f * s, 0.75f, i + 2);
        }
        var k = new Look { Sigma = 0.30f, Lo = 0.04f, Hi = 0.30f, Emit = 0.5f, Glow = 0.5f, Zoom = 1.1f, CenterY = 0.47f, Albedo = new[] { 0.24f, 0.20f, 0.17f } };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 1, Power = 1.4f, First = 1, Steps = 111 }; b.Bake(f, k, n, After(0.5f, 2f), null, null); return b;
    }

    static Book Smoke(int n, int cell)
    {
        float s = n / 128f; var r = new Random(19); var f = new Fluid(n) { Buoyancy = 0.035f * s, Vorticity = 0.30f, Drag = 0.965f, Cool = 0.985f, CoolLin = 0.001f }; float c = n / 2f, cy = n * 0.38f;
        for (int i = 0; i < 30; i++)
        {
            var (x, y, z) = Dir(r, -0.8f); float d = 17 * s * (float)r.NextDouble(), v = (1.6f + 2.6f * (float)r.NextDouble()) * s;
            f.Blob(c + x * d, cy + y * d, c + z * d, (6 + 6 * (float)r.NextDouble()) * s, 1.1f, 0.8f, x * v, y * v, z * v, 1.6f * s, 0.40f, i + 40);
        }
        var k = new Look { Sigma = 0.15f, Hi = 0.62f, Zoom = 1.06f, CenterY = 0.5f, Albedo = Grey(0.78f), Sun = Grey(1), Sky = Grey(0.36f) };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 1, Power = 1, First = 2, Steps = 126 }; b.Bake(f, k, n, After(0.4f, 1.5f), null, null); return b;
    }

    // A moving source of gas: position, velocity, radius, start and duration in steps, growth
    struct Src { public float X, Y, Z, U, V, W, R, T0, Life, Grow0, Grow1; }

    static Action<float, float> Emit(Fluid f, Src[] p, float dens, float drag, float push, float radial, float expand, float s, Action<float, float> extra = null, bool fine = false) => (t, dt) =>
    {
        for (int i = 0; i < p.Length; i++)
        {
            float a = t - p[i].T0; if (a < 0 || a > p[i].Life) continue;
            float g = p[i].Grow0 + (p[i].Grow1 - p[i].Grow0) * MathF.Min(1, a / (p[i].Life * 0.75f)); int sub = Math.Max(1, (int)MathF.Ceiling(3 * dt)); if (fine) sub = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(p[i].U * p[i].U + p[i].V * p[i].V + p[i].W * p[i].W) * dt / (p[i].R * g * 0.55f)), sub, 24); // no gaps between drops of a fast, thin jet
            for (int q = 0; q < sub; q++)
            {
                f.Blob(p[i].X, p[i].Y, p[i].Z, p[i].R * g, dens, 0.5f, p[i].U * push, p[i].V * push, p[i].W * push, radial * s, expand, i * 5 + (int)t);
                float h = dt / sub; p[i].X += p[i].U * h; p[i].Y += p[i].V * h; p[i].Z += p[i].W * h; if (p[i].Y < 2 * s) p[i].Y = 2 * s;
            }
            float k = MathF.Pow(drag, dt); p[i].U *= k; p[i].V *= k; p[i].W *= k;
        }
        extra?.Invoke(t, dt);
    };

    static Src Aim(Random r, float c, float y, float lean, float v, float rad, float t0, float life, float g0, float g1, float bias = 0)
    {
        float an = (float)r.NextDouble() * MathF.PI * 2;
        return new Src { X = c, Y = y, Z = c, U = (MathF.Sin(lean) * MathF.Cos(an) + bias) * v, V = MathF.Cos(lean) * v, W = MathF.Sin(lean) * MathF.Sin(an) * v, R = rad, T0 = t0, Life = life, Grow0 = g0, Grow1 = g1 };
    }
    static void Thin(Fluid f, int n, float rate, float top) => Parallel.For(0, n, z => { for (int y = 0; y < n; y++) { float k = 1 - rate * Math.Clamp(1 - y / (n * top), 0, 1); for (int x = 0; x < n; x++) f.Dens[f.I(x, y, z)] *= k; } });

    static Book Mortar(int n, int cell)
    {
        float s = n / 128f; var r = new Random(41); float R1() => (float)r.NextDouble(); var f = new Fluid(n) { Buoyancy = 0.02f * s, Vorticity = 0.30f, Drag = 0.955f, Cool = 0.985f, CoolLin = 0.001f, Ground = true }; var p = new Src[27];
        for (int i = 0; i < p.Length; i++)
            p[i] = i < 13 ? Aim(r, n / 2f, 4 * s, 0.33f * MathF.Sqrt(R1()), (6.0f + 3.6f * R1()) * s, (4.2f + 4.0f * R1()) * s, R1() * 2, 17, 0.35f, 1.3f)
                 : i < 18 ? Aim(r, n / 2f, 4 * s, 0.30f * MathF.Sqrt(R1()) + 0.14f, (9.6f + 1.6f * R1()) * s, (1.8f + 0.8f * R1()) * s, R1() * 2, 13, 1f, 0.4f)
                 : Aim(r, n / 2f, 4 * s, 0.11f * MathF.Sqrt(R1()), (2.4f + 4.2f * R1()) * s, (3.0f + 2.4f * R1()) * s, 3 + 9 * R1(), 20, 0.35f, 1.3f);
        var src = Emit(f, p, 1.15f, 0.905f, 0.6f, 0.35f, 0.05f, s, (t, dt) => { if (t > 9) Thin(f, n, 1 - MathF.Pow(0.86f, dt), 0.36f); });
        var look = new Look { Sigma = 0.42f, Lo = 0.06f, Hi = 0.34f, Ragged = 1.2f, Albedo = Grey(0.70f), Sun = Grey(1.1f), Sky = Grey(0.17f) };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 3.2f, Power = 1.5f, First = 1, Steps = 134 };
        b.Bake(f, look, n, After(0.26f, 1.5f), src, new Grains { Count = 4200, Spread = 0.17f, SpeedLo = 0.33f, SpeedHi = 2.4f, Seconds = 3.2f }); return b;
    }

    // Bullet strikes, frame 1:2. 0 = tall plume, 1 = leaning and knotted, 2 = squat ragged puff
    static Book Jet(int n, int cell, int kind)
    {
        float s = n / 128f; var r = new Random(63 + kind * 17); float R1() => (float)r.NextDouble(); float c = n / 2f;
        var f = new Fluid(n) { Buoyancy = 0.004f * s, Vorticity = kind == 0 ? 0.34f : 0.42f, Drag = kind == 2 ? 0.93f : 0.95f, Cool = 0.98f, Ground = true };
        var p = new Src[kind == 2 ? 24 : 20];
        for (int i = 0; i < p.Length; i++)
        {
            if (kind == 0) p[i] = Aim(r, c, 2 * s, 0.17f * MathF.Sqrt(R1()), (2.6f + 6.0f * R1()) * s, (2.0f + 2.0f * R1()) * s, R1() * 4, 24, 0.6f, 2.1f);
            else if (kind == 1) { bool late = i > 11; p[i] = Aim(r, c, 2 * s, 0.14f * MathF.Sqrt(R1()), (late ? 2.2f + 2.2f * R1() : 5.2f + 2.4f * R1()) * s, (2.2f + 2.2f * R1()) * s, late ? 4 + 5 * R1() : R1() * 2, 22, 0.6f, 2.0f, late ? -0.13f : 0.15f); }
            else { float q = R1(); p[i] = Aim(r, c, 2 * s, 0.62f * MathF.Sqrt(q), (3.0f + 2.8f * R1()) * s * (1 - 0.2f * q), (2.0f + 2.4f * R1()) * s, R1() * 3, 15, 0.6f, 2.0f); }
        }
        float feed = kind == 2 ? 8 : kind == 1 ? 16 : 26;
        var src = Emit(f, p, 0.95f, 0.925f, 0.6f, 0.15f, 0.02f, s, (t, dt) =>
        {
            if (t < feed) f.Blob(c, 3 * s, c, (kind == 2 ? 2.4f : 3.2f) * s, 0.9f, 0.2f, 0, 4.5f * s, 0, 0.2f * s, 0.02f, (int)t);
            if (t > 6) { float k = MathF.Pow(0.994f, dt); for (int q = 0; q < f.Len; q++) f.Dens[q] *= k; if (kind > 0 && t > 14) Thin(f, n, 1 - MathF.Pow(0.90f, dt), 0.22f); }
        });
        var look = new Look { Sigma = 0.17f, Lo = 0.03f, Hi = 0.70f, Ragged = 1.3f, Albedo = Grey(0.92f), Sun = Grey(1), Sky = Grey(0.30f) };
        var b = new Book { W = cell, H = cell * 2, Cols = 8, Frames = 32, Seconds = 1.3f, Power = 1.2f, First = 4, Steps = 66 };
        b.Bake(f, look, n, After(0.45f, 0.95f), src, new Grains { Count = 1100, Seed = 9 + kind, Spread = kind == 2 ? 0.34f : 0.13f, MaxLean = 0.9f, Lean = kind == 1 ? 0.10f : 0, SpeedLo = 0.6f, SpeedHi = kind == 2 ? 3.6f : 4.6f, DragHi = 4.6f, Gravity = 3.2f, Delay = 0.04f, Opacity = 0.30f, Dark = 0.45f, Bright = 0.95f, Blur = 0.03f, Seconds = 1.3f, Root = 0.006f, OverHigh = 0.4f, OverLow = 0.5f }); return b;
    }

    // Bullet into water: a glassy needle of droplets that stands, breaks up and falls back, with very little mist.
    static Book Water(int n, int cell)
    {
        float s = n / 128f; var r = new Random(91); float R1() => (float)r.NextDouble(); var f = new Fluid(n) { Buoyancy = 0, Vorticity = 0.2f, Drag = 0.93f, Ground = true, Weight = 0.05f * s }; float c = n / 2f; var p = new Src[12];
        for (int i = 0; i < p.Length; i++)
            p[i] = i < 7 ? Aim(r, c, 2 * s, 0.05f * R1(), (3.5f + 4f * R1()) * s, (1.3f + 0.8f * R1()) * s, R1() * 2, 12, 1.2f, 0.5f)
                         : Aim(r, c, 2 * s, 0.55f + 0.35f * R1(), (2.0f + 1.0f * R1()) * s, (1.3f + 0.6f * R1()) * s, 0, 8, 1.1f, 0.4f);
        var src = Emit(f, p, 0.9f, 0.90f, 0.6f, 0, 0, s, (t, dt) => { if (t > 5) { float k = MathF.Pow(0.955f, dt); for (int q = 0; q < f.Len; q++) f.Dens[q] *= k; } });
        var look = new Look { Sigma = 0.12f, Lo = 0.02f, Hi = 0.8f, Ragged = 1.5f, Albedo = Grey(0.95f), Sun = Grey(1), Sky = Grey(0.45f) };
        var b = new Book { W = cell, H = cell * 2, Cols = 8, Frames = 24, Seconds = 1.25f, Power = 1.15f, First = 3, Steps = 55 };
        b.Bake(f, look, n, After(0.12f, 0.9f), src, new Grains { Count = 3600, Seed = 31, Spread = 0.062f, MaxLean = 0.4f, SpeedLo = 0.5f, SpeedHi = 3.5f, DragLo = 0.5f, DragHi = 1.4f, Gravity = 5.2f, Delay = 0.07f, Opacity = 0.62f, Dark = 0.62f, Bright = 1.0f, Blur = 0.028f, Seconds = 2.2f, Root = 0.007f, OverHigh = 0.9f, OverLow = 0.9f }); return b;
    }
}
