using System;

// Alternative shapes of the big effects, so repeated explosions do not play the same picture.
static partial class Program
{
    // 1 = tall mushroom on a stalk, 2 = low and lopsided with a lobe thrown to one side
    static Book Fireball(int n, int cell, int kind)
    {
        float s = n / 128f; var r = new Random(200 + kind * 31); float R1() => (float)r.NextDouble(); float c = n / 2f, cy = n * (kind == 1 ? 0.28f : 0.34f);
        var f = new Fluid(n) { Buoyancy = (kind == 1 ? 0.085f : 0.05f) * s, Vorticity = kind == 1 ? 0.34f : 0.42f, Drag = 0.955f, Cool = 0.968f, CoolLin = 0.004f };
        f.Blob(c, cy, c, (kind == 1 ? 10 : 8) * s, 1.3f, 1.2f, 0, (kind == 1 ? 3 : 0) * s, 0, 4f * s, 0.8f, 1);
        for (int i = 0; i < 32; i++)
        {
            var (x, y, z) = Dir(r, kind == 1 ? -0.1f : -0.35f); float d = (6 + 8 * R1()) * s, v = (3.0f + 4.6f * R1()) * s, rad = (3.2f + 4.6f * R1()) * s;
            if (kind == 1) { bool cap = i < 20; float up = (cap ? 5.5f : 1.5f) * s; f.Blob(c + x * d * 0.7f, cy + (cap ? MathF.Abs(y) * d * 1.3f : -2 * s), c + z * d * 0.7f, rad, 1.25f, 1.15f, x * v * 0.75f, MathF.Abs(y) * v * 0.6f + up, z * v * 0.75f, 1.4f * s, 0.65f, i + 2); }
            else { bool lobe = i < 13; float px = lobe ? 1 : -0.35f; f.Blob(c + (x * 0.7f + px * 0.7f) * d, cy + y * d * 0.8f, c + z * d, rad * (lobe ? 0.85f : 1.1f), 1.25f, 1.15f, x * v * 0.8f + px * 4.6f * s, y * v * 0.7f + (lobe ? 2.8f : 0.6f) * s, z * v * 0.8f, 1.5f * s, 0.70f, i + 2); }
        }
        var k = new Look { Sigma = 0.30f, Lo = 0.04f, Hi = 0.30f, Emit = 0.5f, Glow = 0.5f, Zoom = 1.1f, CenterY = 0.47f, Albedo = new[] { 0.24f, 0.20f, 0.17f } };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 1, Power = 1.4f, First = 1, Steps = 111 }; b.Bake(f, k, n, After(0.5f, 2f), null, null); return b;
    }

    // 1 = wide ragged crown of separate jets, 2 = leaning column that splits in two
    static Book Mortar(int n, int cell, int kind)
    {
        float s = n / 128f; var r = new Random(300 + kind * 23); float R1() => (float)r.NextDouble(); var f = new Fluid(n) { Buoyancy = 0.02f * s, Vorticity = 0.34f, Drag = 0.955f, Cool = 0.985f, CoolLin = 0.001f, Ground = true }; var p = new Src[kind == 1 ? 34 : 30];
        for (int i = 0; i < p.Length; i++)
        {
            float q = R1();
            if (kind == 1)
                p[i] = i < 20 ? Aim(r, n / 2f, 4 * s, 0.66f * MathF.Sqrt(q), (5.2f + 3.6f * R1()) * s * (1 - 0.15f * q), (3.0f + 2.6f * R1()) * s, R1() * 2, 14, 0.7f, 0.9f)
                     : Aim(r, n / 2f, 4 * s, 0.42f * R1(), (2.4f + 3.0f * R1()) * s, (3.6f + 2.6f * R1()) * s, 1 + 5 * R1(), 17, 0.4f, 1.3f);
            else
            {
                bool tall = i < 15, low = i >= 22;
                p[i] = tall ? Aim(r, n / 2f, 4 * s, 0.22f * MathF.Sqrt(q), (6.0f + 3.2f * R1()) * s, (3.2f + 3.0f * R1()) * s, R1() * 2, 17, 0.4f, 1.25f, 0.14f)
                     : low ? Aim(r, n / 2f, 4 * s, 0.20f * MathF.Sqrt(q), (3.0f + 4.4f * R1()) * s, (3.0f + 2.6f * R1()) * s, 1 + 7 * R1(), 18, 0.5f, 1.3f)
                     : Aim(r, n / 2f, 4 * s, 0.26f * MathF.Sqrt(q), (4.4f + 2.2f * R1()) * s, (3.0f + 2.6f * R1()) * s, R1() * 3, 15, 0.4f, 1.2f, -0.30f);
            }
        }
        var src = Emit(f, p, 1.15f, 0.905f, 0.6f, 0.3f, 0.045f, s, (t, dt) => { if (t > 9) Thin(f, n, 1 - MathF.Pow(kind == 1 ? 0.90f : 0.87f, dt), 0.30f); });
        var look = new Look { Sigma = 0.42f, Lo = 0.06f, Hi = 0.34f, Ragged = 1.3f, Albedo = Grey(0.70f), Sun = Grey(1.1f), Sky = Grey(0.17f) };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 3.2f, Power = 1.5f, First = 1, Steps = 134 };
        b.Bake(f, look, n, After(0.26f, 1.5f), src, new Grains { Count = 4600, Seed = 400 + kind, Clumps = kind == 1 ? 26 : 0, Spread = kind == 1 ? 0.40f : 0.21f, Lean = kind == 2 ? 0.08f : 0, SpeedLo = 0.33f, SpeedHi = kind == 1 ? 2.6f : 2.4f, Seconds = 3.2f }); return b;
    }

    // Heavy shell, after film of real ones: a solid mass that throws out a handful of thick, billowing fingers with feathered tips. Never even, never made of specks.
    // 0 = leaning fan of fingers, 1 = separate lumps with one tall billowing head, 2 = raking burst thrown to one side
    static Book Artillery(int n, int cell, int kind)
    {
        float s = n / 128f; var r = new Random(540 + kind * 37); float R1() => (float)r.NextDouble(); var f = new Fluid(n) { Buoyancy = 0.018f * s, Vorticity = 0.55f, Drag = 0.95f, Cool = 0.985f, CoolLin = 0.001f, Ground = true }; var p = new System.Collections.Generic.List<Src>(); float c = n / 2f; var leans = new System.Collections.Generic.List<float>();
        // One finger: blobs following nearly the same path, thick at the root and drawn out to a point, so it reads as one ragged jet.
        void Finger(float lean, float turn, float v, float rad, float late, int parts, float life)
        {
            parts = parts * 2 + 1; leans.Add(lean); for (int i = 0; i < parts; i++)
            {
                float l = lean + (R1() - 0.5f) * (0.10f + 0.22f * i / parts), a = turn + (R1() - 0.5f) * 0.3f, q = v * (1.22f - 0.80f * i / parts) * (0.90f + 0.2f * R1()) * s;
                p.Add(new Src { X = c, Y = 4 * s, Z = c, U = MathF.Sin(l) * MathF.Cos(a) * q, V = MathF.Cos(l) * q, W = MathF.Sin(MathF.Abs(l)) * MathF.Sin(a) * q, R = rad * (0.20f + 0.46f * i / parts + 0.18f * R1()) * s, T0 = late + i * 0.22f, Life = life, Grow0 = 1.0f, Grow1 = i < parts / 3 ? 0.30f : 1.0f });
            }
        }
        if (kind == 0) { float[] lean = { -0.95f, -0.62f, -0.36f, -0.10f, 0.16f, 0.42f, 0.66f, 0.92f }; foreach (var l in lean) Finger(l + (R1() - 0.5f) * 0.12f, (R1() - 0.5f) * 1.5f, (6.2f + 2.6f * R1()) * (l > 0.3f ? 1.12f : 0.92f), 3.6f + 1.4f * R1(), R1() * 1.2f, 4, 13); }
        else if (kind == 1) { Finger(0.20f, 0, 8.2f, 5.6f, 0, 7, 16); Finger(-0.50f, 0.3f, 8.0f, 4.6f, 0.3f, 5, 14); Finger(-0.95f, -0.4f, 7.2f, 4.2f, 0.6f, 5, 13); Finger(-0.18f, 0.8f, 7.0f, 3.0f, 1.0f, 3, 13); Finger(0.95f, 0.2f, 5.6f, 4.4f, 1.2f, 4, 12); }
        else { Finger(0.98f, 0.1f, 8.6f, 4.4f, 0, 6, 14); Finger(0.66f, -0.5f, 9.0f, 4.6f, 0.2f, 6, 14); Finger(0.34f, 0.5f, 7.8f, 4.4f, 0.6f, 5, 14); Finger(0.02f, 0.2f, 6.4f, 4.2f, 0.8f, 4, 13); Finger(-0.45f, 0.3f, 5.4f, 4.2f, 1.2f, 4, 12); Finger(-0.95f, 0, 4.6f, 3.6f, 1.2f, 3, 12); }
        // soft points: slim jets of the same dirt between the fingers, quick at first and drawn out to a wisp
        int big = leans.Count; for (int i = 0; i < 13; i++)
        {
            float l = i < 8 ? leans[i % big] + (R1() - 0.5f) * 0.42f : (R1() - 0.5f) * 2.0f + (kind == 2 ? 0.35f : 0), an = (R1() - 0.5f) * 1.8f, v = (7.6f + 3.4f * R1()) * (1 - 0.18f * MathF.Abs(l)), rad = 1.5f + 0.9f * R1(), late = R1() * 1.0f;
            for (int j = 0; j < 5; j++) { float q = v * (1.15f - 0.15f * j) * s, l2 = l + (R1() - 0.5f) * 0.05f; p.Add(new Src { X = c, Y = 4 * s, Z = c, U = MathF.Sin(l2) * MathF.Cos(an) * q, V = MathF.Cos(l2) * q, W = MathF.Sin(MathF.Abs(l2)) * MathF.Sin(an) * q, R = rad * (0.62f + 0.16f * j) * s, T0 = late + j * 0.2f, Life = 12, Grow0 = 1.1f, Grow1 = 0.45f }); }
        }
        // the solid root they all grow out of
        for (int i = 0; i < 44; i++) { bool skirt = i >= 12; p.Add(Aim(r, c, 3 * s, skirt ? 1.15f + 0.30f * R1() : 0.8f * R1(), (skirt ? 2.6f + 5.4f * R1() : 1.6f + 3.0f * R1()) * s, (skirt ? 1.2f + 1.3f * R1() : 4.4f + 3.0f * R1()) * s, R1() * (skirt ? 2 : 5), 14, 0.7f, skirt ? 1.5f : 1.2f, kind == 2 ? 0.2f : 0)); }
        var src = Emit(f, p.ToArray(), 1.15f, 0.90f, 0.6f, 0.28f, 0.04f, s, null, true);
        var look = new Look { Sigma = 0.66f, Lo = 0.04f, Hi = 0.40f, Ragged = 2.0f, Albedo = Grey(0.68f), Sun = Grey(1.15f), Sky = Grey(0.16f) };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 2.8f, Power = 1.5f, First = 1, Steps = 112 };
        b.Bake(f, look, n, After(0.46f, 1.2f), src, new Grains { Count = 350, Seed = 600 + kind, Clumps = leans.Count * 5, Leans = leans.ToArray(), Spread = 0.50f, Lean = kind == 2 ? 0.40f : 0, MaxLean = 1.30f, SpeedLo = 0.5f, SpeedHi = 2.9f, Gravity = 0.8f, Delay = 0.05f, Opacity = 0.30f, Seconds = 1.7f, Root = 0.03f, OverHigh = 0.15f, OverLow = 0.15f, Blur = 0.022f }); return b;
    }

    // The smoke that outruns the dirt: a tight boiling ball punched straight up, drawing a column behind it. 0 = one clean head, 1 = crooked, with a second head lower down.
    static Book Plume(int n, int cell, int kind)
    {
        float s = n / 128f; var r = new Random(910 + kind * 53); float R1() => (float)r.NextDouble(); float c = n / 2f;
        var f = new Fluid(n) { Rounds = (int)(40 * s), Octaves = s > 1.2f ? 4 : 3, Grain = 0.14f / s, Calm = float.Parse(Environment.GetEnvironmentVariable("CALM") ?? "1"), Buoyancy = 0.070f * s, Vorticity = float.Parse(Environment.GetEnvironmentVariable("SWIRL") ?? "0.30"), Drag = 0.962f, Cool = 0.986f, CoolLin = 0.0012f, Ground = true }; var p = new Src[kind == 0 ? 26 : 30];
        for (int i = 0; i < p.Length; i++)
        {
            float q = R1(); bool head = i < 14;
            if (kind == 0) p[i] = head ? Aim(r, c, 6 * s, 0.17f * MathF.Sqrt(q), (4.2f + 1.5f * R1()) * s, (4.2f + 2.6f * R1()) * s, R1() * 2, 13, 0.8f, 1.35f) : Aim(r, c, 4 * s, 0.10f * MathF.Sqrt(q), (2.2f + 1.8f * R1()) * s, (3.0f + 1.8f * R1()) * s, 3 + 16 * R1(), 12, 0.8f, 1.2f);
            else { bool low = i >= 22; p[i] = head ? Aim(r, c, 6 * s, 0.16f * MathF.Sqrt(q), (4.4f + 1.6f * R1()) * s, (3.6f + 2.4f * R1()) * s, R1() * 2, 13, 0.8f, 1.3f, 0.10f) : low ? Aim(r, c, 5 * s, 0.18f * MathF.Sqrt(q), (3.2f + 1.2f * R1()) * s, (3.6f + 2.2f * R1()) * s, 9 + 4 * R1(), 12, 0.8f, 1.3f, -0.16f) : Aim(r, c, 4 * s, 0.10f, (2.4f + 1.6f * R1()) * s, (2.8f + 1.6f * R1()) * s, 3 + 16 * R1(), 12, 0.8f, 1.2f, 0.04f); }
        }
        var src = Emit(f, p, 1.15f, 0.93f, 0.6f, 0.30f, 0.030f, s, (t, dt) => { if (t > 45) Thin(f, n, 1 - MathF.Pow(0.965f, dt), 0.30f); });
        var look = new Look { Sigma = 0.46f, Lo = 0.04f, Hi = 0.42f, Ragged = 1.3f, Albedo = Grey(0.74f), Sun = Grey(1.12f), Sky = Grey(0.22f) };
        var b = new Book { W = cell, H = cell * 2, Cols = 8, Frames = 32, Seconds = 1, Power = 1.5f, First = 3, Steps = 120, From = 7 / 31f, To = 25 / 31f }; b.Bake(f, look, n, After(0.45f, 0.75f), src, null); return b;
    }

    // Hand grenade: dense dark smoke. 0 = low billowing bank, 1 = head on a thick stalk, 2 = lopsided, heaped to one side
    static Book Grenade(int n, int cell, int kind)
    {
        float s = n / 128f; var r = new Random(700 + kind * 41); float R1() => (float)r.NextDouble(); var f = new Fluid(n) { Buoyancy = (kind == 1 ? 0.040f : 0.022f) * s, Vorticity = 0.40f, Drag = 0.955f, Cool = 0.985f, CoolLin = 0.001f, Ground = true }; var p = new Src[38];
        for (int i = 0; i < p.Length; i++)
        {
            float q = R1();
            if (kind == 0) p[i] = Aim(r, n / 2f, 5 * s, 0.35f + 0.95f * MathF.Sqrt(q), (2.6f + 3.4f * R1()) * s, (3.4f + 3.4f * R1()) * s, R1() * 3, 13, 0.7f, 1.4f);
            else if (kind == 1) p[i] = i < 22 ? Aim(r, n / 2f, 5 * s, 0.20f * MathF.Sqrt(q), (5.0f + 2.8f * R1()) * s, (3.8f + 3.0f * R1()) * s, R1() * 3, 16, 0.6f, 1.5f) : Aim(r, n / 2f, 5 * s, 0.4f + 0.8f * q, (1.8f + 2.2f * R1()) * s, (3.2f + 2.4f * R1()) * s, R1() * 4, 13, 0.7f, 1.4f);
            else p[i] = i < 24 ? Aim(r, n / 2f, 5 * s, 0.50f * MathF.Sqrt(q), (3.4f + 3.2f * R1()) * s, (3.6f + 3.2f * R1()) * s, R1() * 3, 14, 0.7f, 1.4f, -0.42f) : Aim(r, n / 2f, 5 * s, 0.6f + 0.5f * q, (3.2f + 2.6f * R1()) * s, (2.8f + 2.2f * R1()) * s, R1() * 2, 13, 0.7f, 1.3f, 0.45f);
        }
        var src = Emit(f, p, 1.15f, 0.90f, 0.6f, 0.35f, 0.05f, s);
        var look = new Look { Sigma = 0.36f, Lo = 0.05f, Hi = 0.40f, Ragged = 1.2f, Albedo = Grey(0.72f), Sun = Grey(1.1f), Sky = Grey(0.20f) };
        var b = new Book { W = cell, H = cell, Cols = 8, Frames = 64, Seconds = 2.4f, Power = 1.5f, First = 1, Steps = 120 };
        b.Bake(f, look, n, After(0.34f, 1.5f), src, new Grains { Count = 1500, Seed = 800 + kind, Spread = 0.75f, MaxLean = 1.40f, SpeedLo = 0.4f, SpeedHi = 3.4f, Gravity = 1.2f, Delay = 0.04f, Opacity = 0.40f, Seconds = 1.6f, Root = 0.015f, OverHigh = 0.2f, OverLow = 0.4f, Blur = 0.05f }); return b;
    }
}
