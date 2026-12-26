using System;
using System.IO;
using System.Threading.Tasks;

// One animation: an evenly paced flipbook plus a coarse motion grid per frame.
sealed class Book
{
    public const int Grid = 8; // cells per side; (Grid+1)^2 vertices
    public int W, H, Cols, Frames; public float Seconds, Power, Steps, First; // clock: u -> Seconds*u^Power, simulation steps likewise
    public float From = 0, To = 1; // the stretch of the animation the frames are spread over
    float Part(float i) => From + (To - From) * i / (Frames - 1f);
    public byte[] Px; public float[] Flow; // per frame and vertex: xy to the next frame, xy from the previous one

    public float Time(float i) => Seconds * MathF.Pow(Math.Max(0, Part(i)), Power);
    public float StepAt(float i) => i < 0 ? 0 : First + Steps * MathF.Pow(Part(i), Power);

    public void Bake(Fluid f, Look k, int n, Func<float, float> erode, Action<float, float> source, Grains grains)
    {
        int atlasW = Cols * W; Px = new byte[atlasW * H * ((Frames + Cols - 1) / Cols) * 4];
        const int V = Grid + 1; Flow = new float[Frames * V * V * 4];
        var r = new Renderer(n, H); var cell = new byte[H * H * 4]; float cur = 0; int x0 = (H - W) / 2;
        for (int i = 0; i < Frames; i++)
        {
            float target = StepAt(i), delta = target - cur; int sub = Math.Max(1, (int)MathF.Ceiling(delta - 1e-3f));
            for (int q = 0; q < sub; q++) { float dt = delta / sub; if (dt < 1e-5f) break; source?.Invoke(cur, dt); f.Step(dt, f.Rounds); cur += dt; }
            cur = target; r.Frame(f, k, erode(Part(i)), cell, H, 0, 0);
            float next = i == Frames - 1 ? 0 : StepAt(i + 1) - target, prev = i == 0 ? 0 : target - StepAt(i - 1);
            int P = W * H; var fx = new float[P]; var fy = new float[P]; var bx = new float[P]; var by = new float[P]; var w = new float[P]; var px = new byte[P * 4];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            {
                int a = x + x0 + y * H, o = x + y * W; float m = W == H ? 1 : Math.Clamp(Math.Min(x, W - 1 - x) / (W * 0.10f), 0, 1);
                for (int c = 0; c < 3; c++) px[o * 4 + c] = cell[a * 4 + c];
                px[o * 4 + 3] = (byte)(cell[a * 4 + 3] * m);
                float gx = r.MoveX[a] * H / W, gy = r.MoveY[a]; fx[o] = gx * next; fy[o] = gy * next; bx[o] = gx * prev; by[o] = gy * prev; w[o] = r.MoveW[a];
            }
            grains?.Draw(px, W, H, Time(i), i == Frames - 1 ? 0 : Time(i + 1) - Time(i), i == 0 ? 0 : Time(i) - Time(i - 1), fx, fy, bx, by, w);
            // Grit that flies out of the frame thins away instead of stopping at a straight edge.
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { float e = Math.Clamp(Math.Min(Math.Min(x, W - 1 - x) / (W * 0.10f), y / (H * 0.06f)), 0, 1); if (e < 1) px[(x + y * W) * 4 + 3] = (byte)(px[(x + y * W) * 4 + 3] * e * e * (3 - 2 * e)); }
            int dx = i % Cols * W, dy = i / Cols * H;
            for (int y = 0; y < H; y++) Buffer.BlockCopy(px, y * W * 4, Px, ((dy + y) * atlasW + dx) * 4, W * 4);
            Reduce(i, fx, fy, bx, by, w);
        }
    }

    void Reduce(int frame, float[] fx, float[] fy, float[] bx, float[] by, float[] w)
    {
        const int V = Grid + 1; var acc = new float[V * V * 5];
        Parallel.For(0, V, vy =>
        {
            for (int vx = 0; vx < V; vx++)
            {
                // vy counts upwards, like texture V
                float cx = vx * W / (float)Grid, cy = (Grid - vy) * H / (float)Grid, rx = W / (float)Grid, ry = H / (float)Grid; int o = (vx + vy * V) * 5;
                for (int y = Math.Max(0, (int)(cy - ry)); y < Math.Min(H, cy + ry); y++)
                    for (int x = Math.Max(0, (int)(cx - rx)); x < Math.Min(W, cx + rx); x++)
                    {
                        int p = x + y * W; float g = (1 - MathF.Abs(x - cx) / rx) * (1 - MathF.Abs(y - cy) / ry); if (g <= 0 || w[p] <= 1e-4f) continue;
                        // f* are already weighted by w
                        acc[o] += g * fx[p]; acc[o + 1] += g * fy[p]; acc[o + 2] += g * bx[p]; acc[o + 3] += g * by[p]; acc[o + 4] += g * w[p];
                    }
            }
        });
        for (int i = 0; i < V * V; i++)
        {
            float a = acc[i * 5 + 4];
            if (a > 1.5f) { for (int c = 0; c < 4; c++) acc[i * 5 + c] /= a; acc[i * 5 + 4] = 1; }
            else for (int c = 0; c < 5; c++) acc[i * 5 + c] = 0;
        }
        // Empty vertices take their neighbours' motion, so edges are carried along rather than sheared.
        for (int it = 0; it < 2 * V; it++)
        {
            var b = (float[])acc.Clone();
            for (int y = 0; y < V; y++) for (int x = 0; x < V; x++)
            {
                int o = (x + y * V) * 5; if (acc[o + 4] > 0) continue; float n = 0; var s = new float[4];
                for (int d = 0; d < 4; d++)
                {
                    int X = x + (d == 0 ? 1 : d == 1 ? -1 : 0), Y = y + (d == 2 ? 1 : d == 3 ? -1 : 0); if (X < 0 || Y < 0 || X >= V || Y >= V) continue;
                    int q = (X + Y * V) * 5; if (acc[q + 4] <= 0) continue; n++; for (int c = 0; c < 4; c++) s[c] += acc[q + c];
                }
                if (n > 0) { for (int c = 0; c < 4; c++) b[o + c] = s[c] / n; b[o + 4] = 1; }
            }
            acc = b;
        }
        for (int i = 0; i < V * V; i++) for (int c = 0; c < 4; c++) Flow[(frame * V * V + i) * 4 + c] = Math.Clamp(acc[i * 5 + c], -0.12f, 0.12f);
    }

    public void Save(string path)
    {
        Png.Save(path + ".png", Px, Cols * W, H * ((Frames + Cols - 1) / Cols));
        using var b = new BinaryWriter(File.Create(path + ".flow")); foreach (var v in Flow) b.Write((short)MathF.Round(v / 0.12f * 32767));
    }
}

// Ballistic grit or droplets drawn as short streaks. Units: frame heights and seconds.
sealed class Grains
{
    public int Count = 4000, Seed = 77, Clumps = 0; // Clumps: bunch the grit into this many uneven spikes
    public float Spread = 0.17f, MaxLean = 1.3f, Lean = 0, SpeedLo = 0.35f, SpeedHi = 2.4f, DragLo = 2.6f, DragHi = 4.4f, Gravity = 1f, Delay = 0.1f;
    public float Opacity = 0.42f, Dark = 0.30f, Bright = 0.72f, Blur = 0.045f, Seconds = 3.2f, Root = 0.012f, OverHigh = 0.05f, OverLow = 0.65f;
    public float[] Leans; // directions the spikes should follow, as many as given, in turn
    float[,] g;

    void Init()
    {
        var r = new Random(Seed); float U() => (float)r.NextDouble(); float Ga() => MathF.Sqrt(-2 * MathF.Log(1 - U())) * MathF.Cos(6.28318f * U()); g = new float[Count, 6];
        var lean = new float[Clumps]; var reach = new float[Clumps]; var width = new float[Clumps]; for (int c = 0; c < Clumps; c++) { do lean[c] = Leans != null ? Leans[c % Leans.Length] + Ga() * 0.07f : Lean + Ga() * Spread; while (MathF.Abs(lean[c]) > MaxLean); reach[c] = 0.45f + 0.65f * U() * (0.4f + 0.6f * U()) + (U() < 0.2f ? 0.25f : 0); width[c] = 0.015f + 0.05f * U(); }
        for (int i = 0; i < Count; i++)
        {
            int k = Clumps > 0 && U() < 0.85f ? (int)(U() * Clumps) : -1; float t; do t = k >= 0 ? lean[k] + Ga() * width[k] : Lean + Ga() * Spread; while (MathF.Abs(t) > MaxLean + 0.1f);
            float v = SpeedLo + (SpeedHi - SpeedLo) * U() * (k >= 0 ? reach[k] : 0.6f); g[i, 0] = Ga() * Root; g[i, 1] = MathF.Sin(t) * v; g[i, 2] = MathF.Cos(t) * v; g[i, 3] = DragLo + (DragHi - DragLo) * U(); g[i, 4] = U() * Delay; g[i, 5] = U();
        }
    }
    (float x, float y) At(int i, float t) { t = MathF.Max(0, t); float k = g[i, 3], e = (1 - MathF.Exp(-k * t)) / k; return (g[i, 0] + g[i, 1] * e, 0.02f + g[i, 2] * e - Gravity * (t - e) / k); }

    public void Draw(byte[] px, int W, int H, float now, float next, float prev, float[] fx, float[] fy, float[] bx, float[] by, float[] w)
    {
        if (g == null) Init();
        float t = now + 0.012f, dt = MathF.Min(Blur, t * 0.5f); int P = W * H; var cov = new float[P]; var val = new float[P]; var m = new float[P, 4]; var mw = new float[P];
        for (int i = 0; i < Count; i++)
        {
            float a = t - g[i, 4]; if (a <= 0) continue; var p1 = At(i, a); if (p1.y < 0.012f) continue;
            var p0 = At(i, a - dt); var pn = At(i, a + next); var pp = At(i, a - prev);
            float X0 = W * 0.5f + p0.x * H, Y0 = (1 - p0.y) * H, X1 = W * 0.5f + p1.x * H, Y1 = (1 - p1.y) * H; int n = Math.Clamp((int)(MathF.Max(MathF.Abs(X1 - X0), MathF.Abs(Y1 - Y0)) * 1.5f) + 1, 1, 80);
            float op = Opacity * (0.5f + g[i, 5]) * Math.Clamp(1.15f - t / Seconds, 0, 1) / MathF.Max(1, MathF.Sqrt(n * 0.16f));
            for (int q = 0; q < n; q++)
            {
                float u = (q + 0.5f) / n, X = X0 + (X1 - X0) * u - 0.5f, Y = Y0 + (Y1 - Y0) * u - 0.5f; int ix = (int)MathF.Floor(X), iy = (int)MathF.Floor(Y);
                if (ix < 2 || iy < 2 || ix >= W - 3 || iy >= H - 2) continue; float ax = X - ix, ay = Y - iy;
                for (int d = 0; d < 4; d++)
                {
                    float wg = (d % 2 == 0 ? 1 - ax : ax) * (d < 2 ? 1 - ay : ay) * op; int o = ix + d % 2 + (iy + d / 2) * W;
                    cov[o] = 1 - (1 - cov[o]) * (1 - wg); val[o] += (Dark + (Bright - Dark) * g[i, 5] - val[o]) * wg; mw[o] += wg;
                    m[o, 0] += (pn.x - p1.x) * H / W * wg; m[o, 1] += (pn.y - p1.y) * wg; m[o, 2] += (p1.x - pp.x) * H / W * wg; m[o, 3] += (p1.y - pp.y) * wg;
                }
            }
        }
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
        {
            int p = x + y * W, o = p * 4; if (cov[p] < 0.004f) continue;
            float ba = px[o + 3] / 255f, high = Math.Clamp((1 - (float)y / H - 0.08f) / 0.30f, 0, 1), a = cov[p] * (1 - ba * (1 - (OverLow + (OverHigh - OverLow) * high))), oa = a + ba * (1 - a); if (oa < 0.004f) continue;
            float v = Math.Clamp(val[p] / MathF.Max(cov[p], 0.25f), Dark * 0.75f, Bright);
            for (int c = 0; c < 3; c++) px[o + c] = (byte)(255 * Math.Clamp((v * a + px[o + c] / 255f * ba * (1 - a)) / oa, 0, 1));
            px[o + 3] = (byte)(255 * oa);
            float s = a / mw[p]; fx[p] += m[p, 0] * s; fy[p] += m[p, 1] * s; bx[p] += m[p, 2] * s; by[p] += m[p, 3] * s; w[p] += a;
        }
    }
}
