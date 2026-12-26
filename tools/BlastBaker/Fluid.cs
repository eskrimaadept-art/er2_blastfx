using System;
using System.Threading.Tasks;

// Small 3D gas solver: MacCormack advection, vorticity confinement, buoyancy, Jacobi projection.
sealed class Fluid
{
    public readonly int N, NN, Len;
    public float[] U, V, W, Dens, Temp, Expand;
    float[] _a, _b, _c, _t, _p, _p2, _div, _cx, _cy, _cz, _cm;
    public float Buoyancy = 0.05f, Vorticity = 0.25f, Drag = 0.985f, Cool = 0.96f, CoolLin = 0.003f, Weight = 0f;
    public bool Ground; public int Rounds = 40, Octaves = 3; public float Grain = 0.14f; // pressure rounds per step; size and depth of the unevenness of fresh smoke

    public Fluid(int n)
    {
        N = n; NN = n * n; Len = n * n * n;
        float[] F() => new float[Len];
        U = F(); V = F(); W = F(); Dens = F(); Temp = F(); Expand = F();
        _a = F(); _b = F(); _c = F(); _t = F(); _p = F(); _p2 = F(); _div = F();
        _cx = F(); _cy = F(); _cz = F(); _cm = F();
    }

    public int I(int x, int y, int z) => x + y * N + z * NN;

    void Each(Action<int> slice) => Parallel.For(1, N - 1, slice);

    float Sample(float[] f, float x, float y, float z, out float lo, out float hi)
    {
        float m = N - 1.001f;
        x = x < 0 ? 0 : x > m ? m : x; y = y < 0 ? 0 : y > m ? m : y; z = z < 0 ? 0 : z > m ? m : z;
        int i = (int)x, j = (int)y, k = (int)z;
        float fx = x - i, fy = y - j, fz = z - k;
        int o = i + j * N + k * NN;
        float a = f[o], b = f[o + 1], c = f[o + N], d = f[o + N + 1];
        float e = f[o + NN], g = f[o + NN + 1], h = f[o + NN + N], l = f[o + NN + N + 1];
        lo = Math.Min(Math.Min(Math.Min(a, b), Math.Min(c, d)), Math.Min(Math.Min(e, g), Math.Min(h, l)));
        hi = Math.Max(Math.Max(Math.Max(a, b), Math.Max(c, d)), Math.Max(Math.Max(e, g), Math.Max(h, l)));
        float p = (a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy;
        float q = (e + (g - e) * fx) * (1 - fy) + (h + (l - h) * fx) * fy;
        return p + (q - p) * fz;
    }

    void Advect(float[] src, float[] dst, float dt)
    {
        Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
            int i = I(x, y, z); _t[i] = Sample(src, x - U[i] * dt, y - V[i] * dt, z - W[i] * dt, out _, out _); } });
        Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
            int i = I(x, y, z);
            float back = Sample(_t, x + U[i] * dt, y + V[i] * dt, z + W[i] * dt, out _, out _);
            Sample(src, x - U[i] * dt, y - V[i] * dt, z - W[i] * dt, out float lo, out float hi);
            float r = _t[i] + 0.5f * (src[i] - back);
            dst[i] = r < lo ? lo : r > hi ? hi : r; } });
    }

    public void Step(float dt = 1, int iterations = 40)
    {
        float drag = MathF.Pow(Drag, dt), cool = MathF.Pow(Cool, dt), coolLin = CoolLin * dt, fade = MathF.Pow(0.6f, dt);
        Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
            int i = I(x, y, z);
            V[i] += (Buoyancy * Temp[i] - Weight * Dens[i]) * dt;
            U[i] *= drag; V[i] *= drag; W[i] *= drag; } });

        if (Vorticity > 0)
        {
            Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
                int i = I(x, y, z);
                float cx = 0.5f * ((W[i + N] - W[i - N]) - (V[i + NN] - V[i - NN]));
                float cy = 0.5f * ((U[i + NN] - U[i - NN]) - (W[i + 1] - W[i - 1]));
                float cz = 0.5f * ((V[i + 1] - V[i - 1]) - (U[i + N] - U[i - N]));
                _cx[i] = cx; _cy[i] = cy; _cz[i] = cz; _cm[i] = MathF.Sqrt(cx * cx + cy * cy + cz * cz); } });
            Parallel.For(2, N - 2, z => { for (int y = 2; y < N - 2; y++) for (int x = 2; x < N - 2; x++) {
                int i = I(x, y, z);
                float gx = _cm[i + 1] - _cm[i - 1], gy = _cm[i + N] - _cm[i - N], gz = _cm[i + NN] - _cm[i - NN];
                float l = Vorticity * dt / (MathF.Sqrt(gx * gx + gy * gy + gz * gz) + 1e-5f);
                gx *= l; gy *= l; gz *= l;
                U[i] += gy * _cz[i] - gz * _cy[i];
                V[i] += gz * _cx[i] - gx * _cz[i];
                W[i] += gx * _cy[i] - gy * _cx[i]; } });
        }

        if (Calm > 0) { Ripple(U, dt); Ripple(V, dt); Ripple(W, dt); }
        Project(iterations);
        Advect(U, _a, dt); Advect(V, _b, dt); Advect(W, _c, dt);
        (U, _a) = (_a, U); (V, _b) = (_b, V); (W, _c) = (_c, W);
        Advect(Dens, _a, dt); (Dens, _a) = (_a, Dens);
        Advect(Temp, _a, dt); (Temp, _a) = (_a, Temp);
        Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
            int i = I(x, y, z); Temp[i] = MathF.Max(0, Temp[i] * cool - coolLin); Expand[i] *= fade; } });
    }

    // Fourth-difference filter along each axis: removes two-cell ripples, leaves anything several cells wide almost untouched.
    public float Calm = 0;
    void Ripple(float[] f, float dt)
    {
        float k = MathF.Min(1, Calm * dt) / 16f; int[] st = { 1, N, NN };
        foreach (int s in st)
        {
            Parallel.For(2, N - 2, z => { for (int y = 2; y < N - 2; y++) { int i = I(2, y, z); for (int x = 2; x < N - 2; x++, i++) _t[i] = f[i - 2 * s] - 4 * f[i - s] + 6 * f[i] - 4 * f[i + s] + f[i + 2 * s]; } });
            Parallel.For(2, N - 2, z => { for (int y = 2; y < N - 2; y++) { int i = I(2, y, z); for (int x = 2; x < N - 2; x++, i++) f[i] -= k * _t[i]; } });
        }
    }

    void Project(int iterations)
    {
        Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
            int i = I(x, y, z);
            if (Ground && y == 1 && V[i] < 0) V[i] = 0;
            float below = Ground && y == 1 ? 0 : V[i - N];
            _div[i] = 0.5f * (U[i + 1] - U[i - 1] + V[i + N] - below + W[i + NN] - W[i - NN]) - Expand[i]; } });
        for (int k = 0; k < iterations; k++)
        {
            Each(z => { for (int y = 1; y < N - 1; y++) { int i = I(1, y, z); for (int x = 1; x < N - 1; x++, i++) {
                float dn = Ground && y == 1 ? _p[i] : _p[i - N];
                _p2[i] = (_p[i + 1] + _p[i - 1] + _p[i + N] + dn + _p[i + NN] + _p[i - NN] - _div[i]) * (1f / 6f); } } });
            (_p, _p2) = (_p2, _p);
        }
        Each(z => { for (int y = 1; y < N - 1; y++) for (int x = 1; x < N - 1; x++) {
            int i = I(x, y, z);
            U[i] -= 0.5f * (_p[i + 1] - _p[i - 1]);
            V[i] -= 0.5f * (_p[i + N] - (Ground && y == 1 ? _p[i] : _p[i - N]));
            W[i] -= 0.5f * (_p[i + NN] - _p[i - NN]); } });
    }

    // Adds a noisy ball of gas carrying an initial velocity.
    public void Blob(float cx, float cy, float cz, float r, float dens, float temp, float vx, float vy, float vz,
                     float radial = 0, float expand = 0, int seed = 0)
    {
        int z0 = Math.Max(1, (int)(cz - r * 1.5f)), z1 = Math.Min(N - 2, (int)(cz + r * 1.5f) + 1);
        Parallel.For(z0, z1 + 1, z => {
            for (int y = Math.Max(1, (int)(cy - r * 1.5f)); y <= Math.Min(N - 2, (int)(cy + r * 1.5f) + 1); y++)
            for (int x = Math.Max(1, (int)(cx - r * 1.5f)); x <= Math.Min(N - 2, (int)(cx + r * 1.5f) + 1); x++)
            {
                float dx = x - cx, dy = y - cy, dz = z - cz, d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                float n = Noise.Fbm(x * Grain + seed * 7.1f, y * Grain, z * Grain, Octaves);
                float s = Math.Clamp((r * (0.85f + 0.65f * n) - d) / (r * 0.3f + 0.5f), 0, 1);
                if (s <= 0) continue;
                int i = I(x, y, z); float k = radial / (d + 1f) * MathF.Min(1, d / (r * 0.5f + 0.01f));
                Dens[i] = MathF.Max(Dens[i], dens * s); Temp[i] = MathF.Max(Temp[i], temp * s);
                U[i] += (vx - U[i]) * s + dx * k * s; V[i] += (vy - V[i]) * s + dy * k * s; W[i] += (vz - W[i]) * s + dz * k * s;
                Expand[i] = MathF.Max(Expand[i], expand * s);
            } });
    }
}

static class Noise
{
    static float H(int x, int y, int z)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 * 31);
        h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
        return (h & 0xFFFFFF) / 8388607.5f - 1f;
    }
    public static float Value(float x, float y, float z)
    {
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y), k = (int)MathF.Floor(z);
        float fx = x - i, fy = y - j, fz = z - k;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
        float L(float a, float b, float t) => a + (b - a) * t;
        return L(L(L(H(i, j, k), H(i + 1, j, k), fx), L(H(i, j + 1, k), H(i + 1, j + 1, k), fx), fy),
                 L(L(H(i, j, k + 1), H(i + 1, j, k + 1), fx), L(H(i, j + 1, k + 1), H(i + 1, j + 1, k + 1), fx), fy), fz);
    }
    public static float Fbm(float x, float y, float z, int oct)
    {
        float s = 0, a = 0.5f;
        for (int o = 0; o < oct; o++) { s += a * Value(x, y, z); x = x * 2.03f + 11.3f; y = y * 2.03f + 5.7f; z = z * 2.03f + 3.1f; a *= 0.5f; }
        return s;
    }
}
