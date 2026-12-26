using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BlastFX
{
    // Reads named textures straight out of the player's own installed game files. Read-only and plain .NET, so it can run on any thread.
    // Nothing of the game's is shipped with the mod; if a file is missing or laid out differently the caller gets null and uses its own pictures.
    public sealed class GameArt : IDisposable
    {
        readonly FileStream _f; readonly List<(long From, long At, long Size, int Packed, int Mode)> _blocks = new(); readonly Dictionary<string, long> _files = new(); int _held = -1; byte[] _block;

        GameArt(string path)
        {
            _f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            var h = new byte[256]; Fill(h, 0, 256); int p = 0; if (Text(h, ref p) != "UnityFS") throw new InvalidDataException("not a bundle");
            uint ver = B4(h, ref p); Text(h, ref p); Text(h, ref p); p += 8; int packed = (int)B4(h, ref p), open = (int)B4(h, ref p); uint flags = B4(h, ref p); long at = ver >= 7 ? (p + 15) / 16 * 16 : p;
            if (packed <= 0 || packed > 1 << 26 || open <= 0 || open > 1 << 26) throw new InvalidDataException("odd directory");
            bool last = (flags & 0x80) != 0; var dir = new byte[packed]; _f.Position = last ? _f.Length - packed : at; Fill(dir, 0, packed); if (!last) at += packed; if ((flags & 0x200) != 0) at = (at + 15) / 16 * 16;
            int mode = (int)flags & 63; if (mode is 2 or 3) dir = Open(dir, open); else if (mode != 0) throw new InvalidDataException("unsupported compression");
            p = 16; int n = (int)B4(dir, ref p); long from = 0; for (int i = 0; i < n; i++) { long size = B4(dir, ref p); long small = B4(dir, ref p); int m = (dir[p] << 8 | dir[p + 1]) & 63; p += 2; _blocks.Add((from, at, size, (int)Math.Min(small, int.MaxValue), m)); from += size; at += small; }
            n = (int)B4(dir, ref p); for (int i = 0; i < n; i++) { long off = B8(dir, ref p); p += 12; _files[Text(dir, ref p)] = off; }
        }
        public void Dispose() => _f.Dispose();

        void Fill(byte[] to, int at, int n) { while (n > 0) { int k = _f.Read(to, at, n); if (k <= 0) throw new EndOfStreamException(); at += k; n -= k; } }
        // Any stretch of the bundle's unpacked contents.
        byte[] Read(long from, int n)
        {
            if (n < 0 || n > 1 << 28) throw new InvalidDataException("odd length"); var o = new byte[n]; int got = 0, lo = 0, hi = _blocks.Count - 1; while (lo < hi) { int m = (lo + hi + 1) / 2; if (_blocks[m].From <= from) lo = m; else hi = m - 1; }
            for (int i = lo; got < n; i++)
            {
                if (i >= _blocks.Count) throw new EndOfStreamException(); var b = _blocks[i]; long skip = from + got - b.From; int take = (int)Math.Min(n - got, b.Size - skip);
                if (b.Mode == 0) { _f.Position = b.At + skip; Fill(o, got, take); }
                else { if (b.Mode is not (2 or 3)) throw new InvalidDataException("unsupported compression"); if (_held != i) { var s = new byte[b.Packed]; _f.Position = b.At; Fill(s, 0, s.Length); _block = Open(s, (int)b.Size); _held = i; } Buffer.BlockCopy(_block, (int)skip, o, got, take); }
                got += take;
            }
            return o;
        }
        static byte[] Open(byte[] s, int n)
        {
            var d = new byte[n]; int i = 0, o = 0;
            while (i < s.Length) { int t = s[i++], l = t >> 4; if (l == 15) { int b; do { b = s[i++]; l += b; } while (b == 255); } Buffer.BlockCopy(s, i, d, o, l); i += l; o += l; if (i >= s.Length) break; int f = s[i] | s[i + 1] << 8; i += 2; int m = t & 15; if (m == 15) { int b; do { b = s[i++]; m += b; } while (b == 255); } m += 4; for (int k = 0; k < m; k++, o++) d[o] = d[o - f]; }
            return d;
        }
        static uint B4(byte[] b, ref int p) { p += 4; return (uint)(b[p - 4] << 24 | b[p - 3] << 16 | b[p - 2] << 8 | b[p - 1]); }
        static long B8(byte[] b, ref int p) { long a = B4(b, ref p); return a << 32 | B4(b, ref p); }
        static string Text(byte[] b, ref int p) { int s = p; while (b[p] != 0) p++; return Encoding.UTF8.GetString(b, s, p++ - s); }
        static int L4(byte[] b, ref int p) { p += 4; return BitConverter.ToInt32(b, p - 4); }
        static void Even(ref int p) => p = (p + 3) & ~3;

        // The raw DXT5 data, all mip levels, of 2048x2048 textures with the given names. Entries stay null when not found.
        byte[][] Find(string[] names)
        {
            var found = new byte[names.Length][]; int left = names.Length; long file = -1; foreach (var kv in _files) if (!kv.Key.Contains(".res")) { file = kv.Value; break; } if (file < 0) return found;
            var h = Read(file, 48); int p = 8; uint ver = B4(h, ref p); if (ver < 22 || h[16] != 0) throw new InvalidDataException("unknown file layout"); p = 20; int meta = (int)B4(h, ref p); p += 8; long data = B8(h, ref p);
            var b = Read(file + 48, meta); p = 0; string made = Text(b, ref p); if (!made.StartsWith("2022.3")) throw new InvalidDataException("made by Unity " + made); p += 4; bool tree = b[p++] != 0; int types = L4(b, ref p); var kind = new int[types];
            for (int i = 0; i < types; i++) { kind[i] = L4(b, ref p); p += 3; if (kind[i] == 114) p += 16; p += 16; if (!tree) continue; int nodes = L4(b, ref p), text = L4(b, ref p); p += nodes * 32 + text; int deps = L4(b, ref p); p += deps * 4; }
            int count = L4(b, ref p);
            for (int i = 0; i < count && left > 0; i++)
            {
                p = (p + 48 + 3 & ~3) - 48; p += 8; long at = BitConverter.ToInt64(b, p); p += 8; int size = L4(b, ref p), type = L4(b, ref p); if (kind[type] != 28 || size > 4096 || size < 64) continue;
                var o = Read(file + data + at, size); int q = 0, len = L4(o, ref q); if (len <= 0 || len > 200) continue; var name = Encoding.UTF8.GetString(o, q, len); int k = Array.IndexOf(names, name); if (k < 0 || found[k] != null) continue;
                // Unity 2022.3 Texture2D; every value used is checked before trusting it.
                q += len; Even(ref q); q += 8; int w = L4(o, ref q), t = L4(o, ref q); q += 8; int format = L4(o, ref q), mips = L4(o, ref q); if (w != 2048 || t != 2048 || format != 12 || mips < 10) continue;
                q += 3; Even(ref q); int group = L4(o, ref q); q += group; Even(ref q); q += 4 + 4 + 4 + 4 + 24 + 4 + 4; int blob = L4(o, ref q); q += blob; Even(ref q); int inline = L4(o, ref q); if (inline != 0) continue;
                long off = BitConverter.ToInt64(o, q); q += 8; int bytes = L4(o, ref q); int pl = L4(o, ref q); var where = Encoding.UTF8.GetString(o, q, pl); where = where.Substring(where.LastIndexOf('/') + 1);
                if (bytes < 5592000 || bytes > 5593000 || !_files.TryGetValue(where, out long res)) continue; found[k] = Read(res + off, bytes); left--;
            }
            return found;
        }

        // Where the pictures live: the fire used by the game's molotovs and burning wrecks, and the one it puts on burning objects.
        public static readonly string[] Bundles = { "er2fxs", "er2bundle" }, Flames = { "EmberFire1", "T_Flamethrower Burst (No Fuel)_Render All_9x9" }; public static readonly int[] Across = { 7, 9 };

        // Adds a fifth row to the 8192x8192 atlas (DXT5, all mip levels, bottom row first) and puts the 2048x2048 pictures in it, left to right. A null picture leaves its place empty.
        public static byte[] Extend(byte[] atlas, byte[][] art)
        {
            const int W = 8192, Old = 8192, New = 10240; static int Level(int w, int h) => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16;
            int total = 0; for (int l = 0; l < 14; l++) total += Level(Math.Max(1, W >> l), Math.Max(1, New >> l)); var o = new byte[total]; int to = 0, from = 0, pic = 0;
            for (int l = 0; l < 14; l++)
            {
                int w = Math.Max(1, W >> l), oldSize = Level(w, Math.Max(1, Old >> l)), newSize = Level(w, Math.Max(1, New >> l)); Buffer.BlockCopy(atlas, from, o, to + newSize - oldSize, oldSize);
                int q = 2048 >> l; if (q >= 4) { int row = q / 4 * 16, wide = w / 4 * 16; for (int a = 0; a < art.Length; a++) if (art[a] != null) for (int y = 0; y < q / 4; y++) Buffer.BlockCopy(art[a], pic + y * row, o, to + y * wide + a * row, row); pic += q / 4 * row; }
                from += oldSize; to += newSize;
            }
            return o;
        }
        // For each frame, which of its 8x8 parts hold any picture (bit = column + row * 8, rows counted upwards).
        public static ulong[] Occupied(byte[] dxt, int across)
        {
            var m = new ulong[across * across]; float cell = 2048f / across;
            for (int by = 0; by < 512; by++) for (int bx = 0; bx < 512; bx++)
            {
                int o = (bx + by * 512) * 16, c = dxt[o + 8] | dxt[o + 9] << 8; if (dxt[o] < 3 && dxt[o + 1] < 3 && (c >> 11) < 2 && (c >> 5 & 63) < 4) continue;
                for (int k = 0; k < 4; k++) { float x = bx * 4 + (k & 1) * 3, y = 2047 - by * 4 - (k >> 1) * 3; int fx = (int)(x / cell), fy = (int)(y / cell), px = (int)((x - fx * cell) / cell * 8), py = 7 - (int)((y - fy * cell) / cell * 8); m[fx + fy * across] |= 1UL << (Math.Clamp(px, 0, 7) + Math.Clamp(py, 0, 7) * 8); }
            }
            return m;
        }

        // Looks through the bundles in order until every texture is found.
        public static byte[][] Load(string folder, string[] bundles, string[] names, out string trouble)
        {
            var all = new byte[names.Length][]; trouble = null;
            foreach (var n in bundles)
            {
                if (Array.IndexOf(all, null) < 0) break; var path = Path.Combine(folder, n); if (!File.Exists(path)) { trouble = n + " is missing"; continue; }
                try { using var g = new GameArt(path); var got = g.Find(names); for (int i = 0; i < all.Length; i++) all[i] ??= got[i]; } catch (Exception e) { trouble = n + ": " + e.Message; }
            }
            if (Array.IndexOf(all, null) >= 0) trouble ??= "not found"; else trouble = null; return all;
        }
    }
}
