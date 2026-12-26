using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

sealed class Look
{
    public float Sigma = 0.16f, Lo = 0.05f, Hi = 0.35f, Emit = 0f, Glow = 0f, Zoom = 1f, CenterY = 0.5f, Ragged = 0.9f;
    public float[] Albedo = { 0.8f, 0.8f, 0.8f }, Sun = { 1.15f, 1.1f, 1.0f }, Sky = { 0.30f, 0.33f, 0.38f };
}

// Orthographic raymarch with sun shadowing, sky ambient and light from the fire inside the smoke.
sealed class Renderer
{
    readonly int N, S; readonly float[] _shadow, _sky, _ext, _glow, _tmp, _noise;
    public Renderer(int n, int size) { N = n; S = size; int l = n * n * n; _shadow = new float[l]; _sky = new float[l]; _ext = new float[l]; _glow = new float[l]; _tmp = new float[l]; _noise = new float[l];
        Parallel.For(0, n, z => { for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float q = 11f / n; _noise[x + y * n + z * n * n] = 0.5f + Noise.Fbm(x * q, y * q, z * q, n > 160 ? 5 : 4); } }); }

    // Motion of what each pixel shows, in frame fractions per simulation step (x right, y up), weighted by W.
    public float[] MoveX, MoveY, MoveW;

    static void Fire(float t, out float r, out float g, out float b)
    {
        // Cooling ramp: white-yellow core, orange body, deep red edge.
        t = Math.Clamp(t, 0, 1.2f);
        float e = t * t * t;
        r = 7.5f * e + 0.9f * t * t; g = 5.2f * e * t + 0.12f * t * t; b = 2.6f * e * t * t;
    }

    void Sweep(float[] dst, float lx, float lz, float k)
    {
        for (int y = N - 1; y >= 0; y--)
        {
            int yy = y;
            Parallel.For(0, N, z => { for (int x = 0; x < N; x++) {
                int i = x + yy * N + z * N * N;
                if (yy == N - 1) { dst[i] = 1; continue; }
                float sx = Math.Clamp(x + lx, 0, N - 1.001f), sz = Math.Clamp(z + lz, 0, N - 1.001f);
                int a = (int)sx, c = (int)sz; float fx = sx - a, fz = sz - c; int o = a + (yy + 1) * N + c * N * N;
                float t = (dst[o] * (1 - fx) + dst[o + 1] * fx) * (1 - fz) + (dst[o + N * N] * (1 - fx) + dst[o + N * N + 1] * fx) * fz;
                float e = (_ext[o] * (1 - fx) + _ext[o + 1] * fx) * (1 - fz) + (_ext[o + N * N] * (1 - fx) + _ext[o + N * N + 1] * fx) * fz;
                dst[i] = t * MathF.Exp(-e * k); } });
        }
    }

    void Blur(float[] f, int r)
    {
        int[] st = { 1, N, N * N };
        for (int ax = 0; ax < 3; ax++)
        {
            int s = st[ax], s1 = st[(ax + 1) % 3], s2 = st[(ax + 2) % 3];
            Parallel.For(0, N, q => { for (int p = 0; p < N; p++) {
                int o = q * s2 + p * s1; float sum = 0;
                for (int k = 0; k <= r; k++) sum += f[o + k * s];
                for (int k = 0; k < N; k++) {
                    _tmp[o + k * s] = sum / (2 * r + 1);
                    if (k + r + 1 < N) sum += f[o + (k + r + 1) * s];
                    if (k - r >= 0) sum -= f[o + (k - r) * s]; } } });
            Array.Copy(_tmp, f, f.Length);
        }
    }

    public void Frame(Fluid f, Look k, float erode, byte[] atlas, int atlasW, int ox, int oy)
    {
        float range = k.Hi - k.Lo, rim = 9f * N / 128f;
        Parallel.For(0, N, z => { for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) {
            int i = x + y * N + z * N * N;
            float d = Math.Clamp((f.Dens[i] - k.Lo - erode * (1 + k.Ragged * _noise[i])) / range, 0, 1); d = d * d * (3 - 2 * d);
            float edge = Math.Min(Math.Min(x, N - 1 - x), Math.Min(N - 1 - y, Math.Min(z, N - 1 - z)));
            if (!f.Ground) edge = Math.Min(edge, y);
            _ext[i] = d * k.Sigma * (128f / N) * Math.Clamp((edge - 2) / rim, 0, 1);
            Fire(f.Temp[i], out float r, out _, out _); _glow[i] = k.Glow > 0 ? r * Math.Clamp((edge - 2) / 9f, 0, 1) : 0; } });
        Sweep(_shadow, -0.55f, -0.45f, 1.2f); Sweep(_sky, 0, 0, 0.5f);
        if (k.Glow > 0) { Blur(_glow, 5); Blur(_glow, 7); }

        var px = new float[S * S * 4]; MoveX = new float[S * S]; MoveY = new float[S * S]; MoveW = new float[S * S]; float mv = k.Zoom / (N - 1f);
        Parallel.For(0, S, py => { for (int pxi = 0; pxi < S; pxi++) {
            float gx = Math.Clamp((0.5f + ((pxi + 0.5f) / S - 0.5f) / k.Zoom) * (N - 1), 0, N - 1.01f), gy = Math.Clamp((k.CenterY + (0.5f - (py + 0.5f) / S) / k.Zoom) * (N - 1), 0, N - 1.01f);
            int a = (int)gx, b = (int)gy; float fx = gx - a, fy = gy - b;
            float w0 = (1 - fx) * (1 - fy), w1 = fx * (1 - fy), w2 = (1 - fx) * fy, w3 = fx * fy;
            float T = 1, R = 0, G = 0, B = 0, hot = 0, mx = 0, my = 0, mw = 0;
            for (int z = 1; z < N - 1 && T > 0.004f; z++) {
                int o = a + b * N + z * N * N;
                float G4(float[] q) => q[o] * w0 + q[o + 1] * w1 + q[o + N] * w2 + q[o + N + 1] * w3;
                float e = G4(_ext), t = k.Emit > 0 ? G4(f.Temp) : 0;
                if (e < 1e-4f && t < 0.12f) continue;
                float sh = G4(_shadow), sk = G4(_sky), gl = G4(_glow) * k.Glow;
                float at = MathF.Exp(-e), ab = T * (1 - at); mx += ab * G4(f.U); my += ab * G4(f.V); mw += ab; float sun = 0.8f * sh + 0.2f * MathF.Pow(sh, 0.25f);
                R += ab * k.Albedo[0] * (sun * k.Sun[0] + (0.35f + 0.65f * sk) * k.Sky[0] + gl);
                G += ab * k.Albedo[1] * (sun * k.Sun[1] + (0.35f + 0.65f * sk) * k.Sky[1] + gl * 0.42f);
                B += ab * k.Albedo[2] * (sun * k.Sun[2] + (0.35f + 0.65f * sk) * k.Sky[2] + gl * 0.12f);
                if (t > 0.12f) { Fire(t, out float r, out float g, out float bl); float m = T * k.Emit * MathF.Min(1, e / (k.Sigma * 0.5f)); R += r * m; G += g * m; B += bl * m; hot += r * m; }
                T *= at; }
            int mi = pxi + py * S; MoveX[mi] = mx * mv; MoveY[mi] = my * mv; MoveW[mi] = mw;
            float A = 1 - T; A = MathF.Max(A, 1 - MathF.Exp(-hot * 1.5f));
            { float bx = Math.Min(pxi, S - 1 - pxi), by = f.Ground ? py : Math.Min(py, S - 1 - py), m = Math.Clamp((Math.Min(bx, by) - 1) / (S * 0.09f), 0, 1); m = m * m * (3 - 2 * m); R *= m; G *= m; B *= m; A *= m; } // never end on a hard cell edge
            int q4 = (pxi + py * S) * 4;
            px[q4] = R; px[q4 + 1] = G; px[q4 + 2] = B; px[q4 + 3] = A; } });

        double sr = 0, sg = 0, sb = 0, sa = 1e-4;
        for (int i = 0; i < px.Length; i += 4) { sr += px[i]; sg += px[i + 1]; sb += px[i + 2]; sa += px[i + 3]; }
        float mr = (float)(sr / sa), mg = (float)(sg / sa), mb = (float)(sb / sa);
        for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) {
            int i = (x + y * S) * 4, o = ((ox + x) + (oy + y) * atlasW) * 4; float A = px[i + 3], w = 0.004f;
            byte C(float c, float m) => (byte)(255 * MathF.Pow(Tone((c + m * w) / (A + w)), 1 / 2.2f));
            atlas[o] = C(px[i], mr); atlas[o + 1] = C(px[i + 1], mg); atlas[o + 2] = C(px[i + 2], mb);
            atlas[o + 3] = (byte)(255 * Math.Clamp(A, 0, 1)); }
    }
    static float Tone(float x) => x < 0.5f ? MathF.Max(0, x) : 0.5f + 0.5f * (1 - MathF.Exp(-(x - 0.5f) * 1.6f));
}

static class Png
{
    static readonly uint[] Crc = Table();
    static uint[] Table() { var t = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[n] = c; } return t; }
    public static void Save(string path, byte[] rgba, int w, int h)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var hd = new byte[13]; Be(hd, 0, w); Be(hd, 4, h); hd[8] = 8; hd[9] = 6; Chunk(fs, "IHDR", hd);
        var raw = new byte[(w * 4 + 1) * h];
        Parallel.For(0, h, y => { int o = y * (w * 4 + 1), s = y * w * 4; raw[o] = y == 0 ? (byte)0 : (byte)2;
            for (int i = 0; i < w * 4; i++) raw[o + 1 + i] = (byte)(rgba[s + i] - (y == 0 ? 0 : rgba[s + i - w * 4])); });
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        Chunk(fs, "IDAT", ms.ToArray()); Chunk(fs, "IEND", Array.Empty<byte>());
    }
    static void Be(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
    static void Chunk(Stream s, string t, byte[] d)
    {
        var l = new byte[4]; Be(l, 0, d.Length); s.Write(l); var b = new byte[d.Length + 4];
        for (int i = 0; i < 4; i++) b[i] = (byte)t[i]; d.CopyTo(b, 4); s.Write(b);
        uint c = 0xFFFFFFFF; foreach (var x in b) c = Crc[(c ^ x) & 255] ^ (c >> 8); Be(l, 0, (int)~c); s.Write(l);
    }
}
