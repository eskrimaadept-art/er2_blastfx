using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

static class Atlas
{
    // Order is shared with BlastCore. Quadrants: fireball smoke mortar artillery / jet0 jet1 jet2 sprites+water
    public static readonly string[] Books = { "fireball", "smoke", "mortar", "artillery", "jet0", "jet1", "jet2", "water", "fireball1", "mortar1", "mortar2", "artillery1", "artillery2", "grenade0", "grenade1", "grenade2" };

    // Reads only PNGs written by Png.Save (RGBA8, filters 0 and 2).
    static byte[] Load(string path, out int w, out int h)
    {
        var b = File.ReadAllBytes(path); int Be(int o) => b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3];
        int W = w = Be(16), H = h = Be(20), len = Be(33); using var z = new ZLibStream(new MemoryStream(b, 41, len), CompressionMode.Decompress);
        using var ms = new MemoryStream(); z.CopyTo(ms); var raw = ms.ToArray(); var px = new byte[W * H * 4]; int row = W * 4 + 1;
        for (int y = 0; y < H; y++) for (int i = 0; i < W * 4; i++) px[y * W * 4 + i] = (byte)(raw[y * row + 1 + i] + (raw[y * row] == 2 ? px[(y - 1) * W * 4 + i] : 0));
        return px;
    }

    // For each frame, which cells of an 8x8 grid hold any visible picture (bit = column + row * 8, rows counted upwards). Lets the game skip empty space.
    static void Occupied(Stream to, byte[] px, int w, int frames, int cellH)
    {
        for (int f = 0; f < frames; f++)
        {
            ulong m = 0; int ox = f % 8 * 256, oy = f / 8 * cellH;
            for (int y = 0; y < cellH; y++) for (int x = 0; x < 256; x++) if (px[((oy + y) * w + ox + x) * 4 + 3] > 2) m |= 1UL << (x / 32 + (7 - y * 8 / cellH) * 8);
            to.Write(BitConverter.GetBytes(m));
        }
    }

    static byte[] Half(byte[] s, int w, int h)
    {
        var d = new byte[w / 2 * (h / 2) * 4];
        Parallel.For(0, h / 2, y =>
        {
            for (int x = 0; x < w / 2; x++)
            {
                int o = (y * (w / 2) + x) * 4, n = 0; float a = 0, r = 0, g = 0, b = 0, r1 = 0, g1 = 0, b1 = 0;
                for (int k = 0; k < 4; k++) { int i = ((y * 2 + k / 2) * w + x * 2 + k % 2) * 4; float q = s[i + 3]; a += q; r += s[i] * q; g += s[i + 1] * q; b += s[i + 2] * q; r1 += s[i]; g1 += s[i + 1]; b1 += s[i + 2]; n++; }
                if (a < 1) { r = r1; g = g1; b = b1; } float t = a < 1 ? n : a; d[o] = (byte)(r / t + 0.5f); d[o + 1] = (byte)(g / t + 0.5f); d[o + 2] = (byte)(b / t + 0.5f); d[o + 3] = (byte)(a / n + 0.5f);
            }
        });
        return d;
    }

    // The two plumes, each a 2048 square with mips, for the free places in the row that also holds the game's flames; then their motion and masks.
    public static void Plumes(string dir, string path)
    {
        using var fs = File.Create(path); using var zs = new ZLibStream(fs, CompressionLevel.Optimal); var flow = new MemoryStream(); var masks = new MemoryStream();
        for (int i = 0; i < 2; i++) { var s = Load(Path.Combine(dir, "plume" + i + ".png"), out int w, out int h); if (w == 4096 && h == 4096) { s = Half(s, w, h); w = h = 2048; } if (w != 2048 || h != 2048) throw new Exception("plume is " + w + "x" + h); flow.Write(File.ReadAllBytes(Path.Combine(dir, "plume" + i + ".flow"))); Occupied(masks, s, w, 32, 512); Pack(s, w, h, zs); }
        zs.Write(flow.ToArray()); zs.Write(masks.ToArray());
    }

    public static void Build(string dir, string texPath, string flowPath)
    {
        const int q = 2048, c = 512; int W = q * 4, H = q * 4, sx = q * 3, sy = q; var px = new byte[W * H * 4];
        using (var fo = File.Create(flowPath)) using (var z = new ZLibStream(fo, CompressionLevel.Optimal))
        {
            var masks = new MemoryStream();
            for (int i = 0; i < Books.Length; i++)
            {
                var s = Load(Path.Combine(dir, Books[i] + ".png"), out int w, out int h); int ox = i % 4 * q, oy = i / 4 * q + (i == 7 ? c : 0); if (w != q || oy % q + h > q) throw new Exception(Books[i] + " is " + w + "x" + h);
                for (int y = 0; y < h; y++) Buffer.BlockCopy(s, y * w * 4, px, ((y + oy) * W + ox) * 4, w * 4);
                var fl = File.ReadAllBytes(Path.Combine(dir, Books[i] + ".flow")); z.Write(fl); Occupied(masks, s, w, fl.Length / (81 * 4 * 2), Books[i].StartsWith("jet") || Books[i] == "water" ? 512 : 256);
            }
            z.Write(masks.ToArray());
        }
        void Fill(int ox, int oy, int n, Func<float, float, (float c, float a)> f)
        {
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { var (v, a) = f((x + 0.5f) / n * 2 - 1, (y + 0.5f) / n * 2 - 1); int o = ((oy + y) * W + ox + x) * 4; px[o] = px[o + 1] = px[o + 2] = (byte)(255 * Math.Clamp(v, 0, 1)); px[o + 3] = (byte)(255 * Math.Clamp(a, 0, 1)); }
        }
        // glow
        Fill(sx, sy, c, (x, y) => { float r = MathF.Sqrt(x * x + y * y), k = MathF.Max(0, 1 - r); return (1, k * k * (0.35f + 0.65f * k) + 0.6f * MathF.Pow(k, 6)); });
        // streak
        Fill(sx + c, sy, c, (x, y) => { float n = Noise.Fbm(x * 2.2f + 9, y * 7f, 3, 4), k = MathF.Max(0, 1 - MathF.Abs(x + 0.22f * Noise.Fbm(2, y * 5, 8, 3)) * 1.25f); return (0.80f + 0.35f * n - 0.12f * x, Math.Clamp(k * k * (1.35f + 1.5f * n), 0, 1)); });
        // clods
        for (int i = 0; i < 4; i++) { int id = i; Fill(sx + c * 2 + i * 128, sy, 128, (x, y) => { float an = MathF.Atan2(y, x), e = 0.62f + 0.42f * Noise.Fbm(MathF.Cos(an) * 1.7f + id * 9, MathF.Sin(an) * 1.7f, id * 4, 3), r = MathF.Sqrt(x * x + y * y); return (0.62f - 0.28f * y + 0.35f * Noise.Fbm(x * 5, y * 5, id, 3), (e - r) * 12); }); }
        // foam ring on water
        Fill(sx + c * 2, sy + 192, 256, (x, y) => { float an = MathF.Atan2(y, x), r = MathF.Sqrt(x * x + y * y), n = Noise.Fbm(MathF.Cos(an) * 4, MathF.Sin(an) * 4, r * 5, 4), d = (r - 0.74f - 0.08f * n) / 0.10f, d2 = (r - 0.42f) / 0.07f; return (0.95f, (MathF.Exp(-d * d) * (0.75f + 0.8f * n) + 0.35f * MathF.Exp(-d2 * d2) * (0.6f + n)) * Math.Clamp((0.98f - r) * 12, 0, 1)); });
        // spark: a thin streak with a bright head (top) and a tail that tapers and fades
        Fill(sx + c * 2 + 256, sy + 192, 256, (x, y) => { float s = (y + 1) / 2, head = Math.Clamp(s / 0.10f, 0, 1), w = 0.62f * MathF.Pow(1 - s, 0.8f) * MathF.Sqrt(head) + 0.02f, g = x / w; return (1, MathF.Exp(-g * g * 4f) * MathF.Pow(1 - s, 1.3f) * head); });
        // powder splash
        Fill(sx + c * 3, sy, c, (x, y) => { float r = MathF.Sqrt(x * x + y * y), an = MathF.Atan2(y, x), ray = Noise.Fbm(MathF.Cos(an) * 5, MathF.Sin(an) * 5, r * 1.2f, 4), sp = Noise.Fbm(x * 16, y * 16, 5, 3), e = 0.72f + 0.6f * ray; return (0.85f + 0.25f * sp, Math.Clamp((e - r) * 1.7f, 0, 1) * Math.Clamp(1.05f - 0.5f * r + 1.5f * sp * r, 0, 1) * Math.Clamp((0.97f - r) * 8, 0, 1)); });

        int total = 0; for (int w = W, h = H; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2)) { total += (w + 3) / 4 * ((h + 3) / 4) * 16; if (w == 1 && h == 1) break; }
        using var fs = File.Create(texPath); using var bw = new BinaryWriter(fs); bw.Write(W); bw.Write(H); bw.Write(total); bw.Flush();
        using var zs = new ZLibStream(fs, CompressionLevel.Optimal); Pack(px, W, H, zs);
    }

    static void Pack(byte[] px, int W, int H, Stream zs)
    {
        var lin = new float[256]; for (int i = 0; i < 256; i++) { float v = i / 255f; lin[i] = v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f); }
        Parallel.For(0, W * H, i => { float a = px[i * 4 + 3] / 255f; for (int k = 0; k < 3; k++) { float v = lin[px[i * 4 + k]] * a; v = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f; px[i * 4 + k] = (byte)(255 * v + 0.5f); } });

        // Ship it GPU-ready (DXT5, full mip chain, bottom row first) so the game never has to decode or compress it.
        var m = new byte[px.Length]; for (int y = 0; y < H; y++) Buffer.BlockCopy(px, y * W * 4, m, (H - 1 - y) * W * 4, W * 4);
        for (int w = W, h = H; ;)
        {
            zs.Write(Encode(m, w, h)); if (w == 1 && h == 1) break;
            int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2), sw = w, sh = h; var d = new byte[nw * nh * 4]; var src = m;
            Parallel.For(0, nh, y =>
            {
                for (int x = 0; x < nw; x++)
                {
                    float r = 0, g = 0, b = 0, a = 0, wt = 1e-3f;
                    for (int k = 0; k < 4; k++) { int o = (Math.Min(sw - 1, x * 2 + k % 2) + Math.Min(sh - 1, y * 2 + k / 2) * sw) * 4; float al = 1; r += src[o] * al; g += src[o + 1] * al; b += src[o + 2] * al; a += src[o + 3]; wt += al; }
                    int t = (x + y * nw) * 4; d[t] = (byte)(r / wt); d[t + 1] = (byte)(g / wt); d[t + 2] = (byte)(b / wt); d[t + 3] = (byte)(a / 4);
                }
            });
            m = d; w = nw; h = nh;
        }
    }

    static byte[] Encode(byte[] px, int w, int h)
    {
        int bw = (w + 3) / 4, bh = (h + 3) / 4; var o = new byte[bw * bh * 16];
        Parallel.For(0, bh, by =>
        {
            var c = new float[48]; var al = new byte[16];
            for (int bx = 0; bx < bw; bx++)
            {
                int t = (bx + by * bw) * 16; float mr = 0, mg = 0, mb = 0, wt = 0; byte a0 = 0, a1 = 255;
                for (int i = 0; i < 16; i++)
                {
                    int s = (Math.Min(w - 1, bx * 4 + i % 4) + Math.Min(h - 1, by * 4 + i / 4) * w) * 4; c[i * 3] = px[s]; c[i * 3 + 1] = px[s + 1]; c[i * 3 + 2] = px[s + 2]; al[i] = px[s + 3];
                    a0 = Math.Max(a0, al[i]); a1 = Math.Min(a1, al[i]); float q = 1; mr += c[i * 3] * q; mg += c[i * 3 + 1] * q; mb += c[i * 3 + 2] * q; wt += q;
                }
                mr /= wt; mg /= wt; mb /= wt;
                o[t] = a0; o[t + 1] = a1; ulong bits = 0;
                if (a0 > a1) for (int i = 0; i < 16; i++) { int k = (int)MathF.Round((a0 - al[i]) * 7f / (a0 - a1)); bits |= (ulong)(k == 0 ? 0 : k == 7 ? 1 : k + 1) << (3 * i); }
                for (int i = 0; i < 6; i++) o[t + 2 + i] = (byte)(bits >> (8 * i));
                // principal axis of the block's colours, weighted by opacity
                float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                for (int i = 0; i < 16; i++) { float q = 1, r = c[i * 3] - mr, g = c[i * 3 + 1] - mg, b = c[i * 3 + 2] - mb; xx += q * r * r; xy += q * r * g; xz += q * r * b; yy += q * g * g; yz += q * g * b; zz += q * b * b; }
                float vx = 0.577f, vy = 0.577f, vz = 0.577f;
                for (int k = 0; k < 6; k++) { float nx = xx * vx + xy * vy + xz * vz, ny = xy * vx + yy * vy + yz * vz, nz = xz * vx + yz * vy + zz * vz, l = MathF.Sqrt(nx * nx + ny * ny + nz * nz); if (l < 1e-6f) break; vx = nx / l; vy = ny / l; vz = nz / l; }
                float lo = 1e9f, hi = -1e9f;
                for (int i = 0; i < 16; i++) { float d = (c[i * 3] - mr) * vx + (c[i * 3 + 1] - mg) * vy + (c[i * 3 + 2] - mb) * vz; lo = MathF.Min(lo, d); hi = MathF.Max(hi, d); }
                if (hi < lo) lo = hi = 0;
                ushort P(float d) { int r = (int)MathF.Round(Math.Clamp(mr + vx * d, 0, 255) * 31 / 255), g = (int)MathF.Round(Math.Clamp(mg + vy * d, 0, 255) * 63 / 255), b = (int)MathF.Round(Math.Clamp(mb + vz * d, 0, 255) * 31 / 255); return (ushort)(r << 11 | g << 5 | b); }
                ushort e0 = P(hi), e1 = P(lo); if (e0 < e1) (e0, e1) = (e1, e0);
                o[t + 8] = (byte)e0; o[t + 9] = (byte)(e0 >> 8); o[t + 10] = (byte)e1; o[t + 11] = (byte)(e1 >> 8); if (e0 == e1) continue;
                float r0 = (e0 >> 11) * 255f / 31, g0 = (e0 >> 5 & 63) * 255f / 63, b0 = (e0 & 31) * 255f / 31, dr = (e1 >> 11) * 255f / 31 - r0, dg = (e1 >> 5 & 63) * 255f / 63 - g0, db = (e1 & 31) * 255f / 31 - b0, len = dr * dr + dg * dg + db * db; uint ix = 0;
                for (int i = 0; i < 16; i++) { int k = (int)MathF.Round(Math.Clamp(((c[i * 3] - r0) * dr + (c[i * 3 + 1] - g0) * dg + (c[i * 3 + 2] - b0) * db) / len, 0, 1) * 3); ix |= (uint)(k == 0 ? 0 : k == 3 ? 1 : k + 1) << (2 * i); }
                for (int i = 0; i < 4; i++) o[t + 12 + i] = (byte)(ix >> (8 * i));
            }
        });
        return o;
    }

    // Decodes the shipped file's top mip, so previews show exactly what the game will get.
    public static byte[] Decode(string path, out int W, out int H)
    {
        using var fs = File.OpenRead(path); var br = new BinaryReader(fs); int w = W = br.ReadInt32(), h = H = br.ReadInt32(); br.ReadInt32(); var d = new byte[w * h];
        using (var z = new ZLibStream(fs, CompressionMode.Decompress)) { int n = 0; while (n < d.Length) { int k = z.Read(d, n, d.Length - n); if (k <= 0) throw new Exception("short texture"); n += k; } }
        return Decode(d, w, h);
    }
    public static byte[] Raw(string path) { using var fs = File.OpenRead(path); var br = new BinaryReader(fs); br.ReadInt64(); br.ReadInt32(); using var z = new ZLibStream(fs, CompressionMode.Decompress); using var ms = new MemoryStream(); z.CopyTo(ms); return ms.ToArray(); }
    public static byte[] Decode(byte[] d, int w, int h)
    {
        var px = new byte[w * h * 4];
        Parallel.For(0, h / 4, by =>
        {
            for (int bx = 0; bx < w / 4; bx++)
            {
                int t = (bx + by * (w / 4)) * 16, a0 = d[t], a1 = d[t + 1], e0 = d[t + 8] | d[t + 9] << 8, e1 = d[t + 10] | d[t + 11] << 8; ulong ab = 0; for (int i = 0; i < 6; i++) ab |= (ulong)d[t + 2 + i] << (8 * i); uint ix = BitConverter.ToUInt32(d, t + 12);
                for (int i = 0; i < 16; i++)
                {
                    int ai = (int)(ab >> (3 * i) & 7), ci = (int)(ix >> (2 * i) & 3); float A = ai == 0 ? a0 : ai == 1 ? a1 : a0 > a1 ? ((8 - ai) * a0 + (ai - 1) * a1) / 7f : ai == 6 ? 0 : ai == 7 ? 255 : ((6 - ai) * a0 + (ai - 1) * a1) / 5f, u = ci == 0 ? 0 : ci == 1 ? 1 : ci == 2 ? 1 / 3f : 2 / 3f;
                    int x = bx * 4 + i % 4, y = h - 1 - (by * 4 + i / 4), o = (x + y * w) * 4;
                    px[o] = (byte)((e0 >> 11) * 255f / 31 * (1 - u) + (e1 >> 11) * 255f / 31 * u); px[o + 1] = (byte)((e0 >> 5 & 63) * 255f / 63 * (1 - u) + (e1 >> 5 & 63) * 255f / 63 * u); px[o + 2] = (byte)((e0 & 31) * 255f / 31 * (1 - u) + (e1 & 31) * 255f / 31 * u); px[o + 3] = (byte)A;
                }
            }
        });
        return px;
    }
}
