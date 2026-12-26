using System;
using System.Collections.Generic;
using System.Numerics;

namespace BlastFX
{
    // How an effect meets solid things. Hard = lies on a surface; the rest fade out over a growing distance.
    public enum Soft : byte { Hard, Small, Medium, Large }

    public struct Group { public float Distance; public int Start, Count; public Soft Soft; }

    // Ground heights around a blast, relative to its centre: the centre plus two rings of eight.
    public sealed class Land
    {
        public const int Spokes = 8;
        public readonly float Radius; readonly float[] _h = new float[Spokes * 2]; public readonly bool Flat; public readonly float Lowest;

        // probe(x, z) returns the height at an offset from the centre, or NaN where there is nothing below (a cliff edge).
        public Land(float radius, Func<float, float, float> probe)
        {
            Radius = radius; float most = 0;
            for (int i = 0; i < Spokes * 2; i++)
            {
                float a = i % Spokes * MathF.PI * 2 / Spokes, r = radius * (i < Spokes ? 0.5f : 1f), h = probe(MathF.Cos(a) * r, MathF.Sin(a) * r);
                _h[i] = float.IsNaN(h) ? -radius * 1.5f : Math.Clamp(h, -radius * 1.5f, radius); most = MathF.Max(most, MathF.Abs(_h[i])); Lowest = MathF.Min(Lowest, _h[i]);
            }
            Flat = most < radius * 0.03f;
        }

        public float At(float x, float z)
        {
            float r = MathF.Sqrt(x * x + z * z) / Radius * 2; if (r < 1e-4f) return 0;
            float s = MathF.Atan2(z, x) / (MathF.PI * 2) * Spokes; if (s < 0) s += Spokes; int i = (int)s % Spokes, j = (i + 1) % Spokes; float f = s - MathF.Floor(s);
            float inner = _h[i] + (_h[j] - _h[i]) * f; if (r <= 1) return inner * r;
            float outer = _h[i + Spokes] + (_h[j + Spokes] - _h[i + Spokes]) * f; return inner + (outer - inner) * MathF.Min(1, r - 1);
        }
    }

    // Something that moves, such as a tank rolling on with its engine alight. Offset = how far it has travelled since the blast.
    public sealed class Anchor { public Vector3 Offset; public bool Shared; } // Shared = the game is drawing its own fire here as well

    // Splits the sorted effects into distance layers so the engine can draw them in the right order with the game's own smoke.
    public sealed class Layers
    {
        public const int MaxLayers = 14, Classes = 4;
        static readonly float[] Fixed = { 10, 20, 36, 62, 105, 180 };
        readonly List<float> _cuts = new List<float>();
        public readonly int[] Quads = new int[MaxLayers * Classes]; readonly float[] _near = new float[MaxLayers], _far = new float[MaxLayers];

        // clouds: distances of the game's smoke clouds. Each becomes an exact boundary.
        public void Cut(List<float> clouds)
        {
            _cuts.Clear(); for (int i = 0; i < clouds.Count && _cuts.Count < MaxLayers - 1 - Fixed.Length; i++) _cuts.Add(clouds[i]);
            foreach (var f in Fixed) { bool close = false; for (int i = 0; i < clouds.Count; i++) if (MathF.Abs(clouds[i] - f) < f * 0.15f) close = true; if (!close) _cuts.Add(f); }
            _cuts.Sort(); Array.Clear(Quads, 0, Quads.Length); for (int i = 0; i < MaxLayers; i++) { _near[i] = float.MaxValue; _far[i] = 0; }
        }
        public int Slot(in Group g)
        {
            int l = 0; while (l < _cuts.Count && g.Distance > _cuts[l]) l++;
            _near[l] = MathF.Min(_near[l], g.Distance); _far[l] = MathF.Max(_far[l], g.Distance); int s = l * Classes + (int)g.Soft; Quads[s] += g.Count; return s;
        }
        // The distance the engine should sort this slot at: always strictly on the correct side of every boundary.
        public float SortDistance(int slot)
        {
            int l = slot / Classes, c = slot % Classes; float lo = l == 0 ? 0 : _cuts[l - 1], hi = l < _cuts.Count ? _cuts[l] : MathF.Max(lo * 1.5f, _far[l] + 1);
            float mid = Math.Clamp((_near[l] + _far[l]) * 0.5f, lo + (hi - lo) * 0.2f, hi - (hi - lo) * 0.2f), step = (hi - lo) * 0.02f;
            return MathF.Max(0.05f, mid + (c == 0 ? 2 : c == 3 ? 1 : c == 2 ? 0 : -1) * step); // surface marks first, then big soft smoke, then details
        }
    }
}
