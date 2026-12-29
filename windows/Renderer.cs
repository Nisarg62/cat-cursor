using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

/// A picture in memory that both the GPU copy and GDI+ can write to. Premultiplied, top row first.
sealed class Surface : IDisposable
{
    public readonly int w, h; public readonly IntPtr bits, dc; public readonly Bitmap bmp;
    readonly IntPtr dib, old;
    public Surface(int w, int h)
    {
        this.w = w; this.h = h; dc = Native.CreateCompatibleDC(IntPtr.Zero);
        var bi = new Native.BITMAPINFO { size = 40, w = w, h = -h, planes = 1, bpp = 32 };
        dib = Native.CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) throw new InvalidOperationException("Windows could not make a picture of " + w + " x " + h);
        old = Native.SelectObject(dc, dib); bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
    }
    public unsafe void Clear() { var p = (uint*)bits; for (int i = 0; i < w * h; i++) p[i] = 0; }
    /// A second picture of the same size, for what goes behind this one.
    public Surface Back => back ?? (back = new Surface(w, h)); Surface back;
    /// Puts `Back` behind what is already here. Both hold colours that are multiplied by their alpha.
    public unsafe void PutBack()
    {
        byte* p = (byte*)bits, q = (byte*)Back.bits;
        for (int i = 0; i < w * h; i++, p += 4, q += 4) { int k = 255 - p[3]; if (k > 0 && q[3] > 0) for (int c = 0; c < 4; c++) p[c] += (byte)((q[c] * k + 127) / 255); }
    }
    public void Dispose() { back?.Dispose(); bmp.Dispose(); Native.SelectObject(dc, old); Native.DeleteObject(dib); Native.DeleteDC(dc); }
}

/// Draws the cat with Direct3D 11, which every Windows 10 and 11 has. Without a graphics card it falls back to the processor.
sealed unsafe class Renderer
{
    static Renderer shared; static readonly object gate = new object();
    public static Renderer Shared { get { lock (gate) return shared ?? (shared = new Renderer()); } }
    public bool Software { get; private set; }

    IntPtr dev, ctx, vs, ps, cbU, cbP, cbL, cbT, blend, sparkVs, sparkPs, cbS;
    sealed class Target { public int w, h; public IntPtr tex, rtv, staging; public long used; }
    readonly List<Target> targets = new List<Target>(); long clock;

    [StructLayout(LayoutKind.Sequential)] struct Tex2D { public int w, h, mips, array, format, sampleCount, sampleQuality, usage, bind, cpu, misc; }
    [StructLayout(LayoutKind.Sequential)] struct Buf { public int size, usage, bind, cpu, misc, stride; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr data; public int row, depth; }
    [StructLayout(LayoutKind.Sequential)] struct Viewport { public float x, y, w, h, min, max; }
    [StructLayout(LayoutKind.Sequential)] struct BlendDesc { public int coverage, independent, on, src, dst, op, srcA, dstA, opA, mask; fixed int others[56]; }

    // The picture is drawn in squares. Each has its share of the list: where it starts, where the bones end that are near it, and where those end whose shadow falls on it. The shader has room for this many.
    const int Bones = 100, Entries = 8192, Squares = 400;
    [StructLayout(LayoutKind.Sequential)] struct Tile { public V4 box; public uint from, near, to, none; }
    readonly uint[] list = new uint[Entries]; readonly Tile[] tiles = new Tile[Squares]; readonly V3[] near = new V3[Bones], cast = new V3[Bones], row = new V3[2 * Bones];

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint nLevels, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
    [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] src, IntPtr n, string name, IntPtr defines, IntPtr include, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);
    [DllImport("d3dcompiler_47.dll")] static extern int D3DCreateBlob(IntPtr size, out IntPtr blob);

    static void* Fn(IntPtr o, int i) => (*(void***)o)[i];
    static void Ok(int hr, string what) { if (hr < 0) throw new InvalidOperationException(what + " failed (0x" + hr.ToString("X8") + ")"); }
    static void Release(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }

    Renderer() { Create(); }
    void Create()
    {
        // 1 = graphics card, 5 = WARP, Windows' own software renderer
        int hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out _, out ctx);
        Software = hr < 0;
        if (hr < 0) Ok(D3D11CreateDevice(IntPtr.Zero, 5, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out _, out ctx), "Starting Direct3D 11");
        vs = Shader("cat.hlsl", "vs", true); ps = Shader("cat.hlsl", "fs", false);
        cbU = Buffer(sizeof(Uniforms)); cbP = Buffer(sizeof(Prim) * Bones); cbL = Buffer(sizeof(uint) * Entries); cbT = Buffer(sizeof(Tile) * Squares);
        var d = new BlendDesc { on = 1, src = 2, dst = 6, op = 1, srcA = 2, dstA = 6, opA = 1, mask = 15 }; IntPtr p;     // premultiplied "over"
        Ok(((delegate* unmanaged[Stdcall]<IntPtr, BlendDesc*, IntPtr*, int>)Fn(dev, 20))(dev, &d, &p), "Blending"); blend = p;
    }
    void Reset()        // the graphics driver was updated or crashed: start over
    {
        foreach (var t in targets) Free(t);
        targets.Clear(); Release(ref cbU); Release(ref cbP); Release(ref cbL); Release(ref cbT); Release(ref cbS); Release(ref blend); Release(ref sparkVs); Release(ref sparkPs); Release(ref vs); Release(ref ps); Release(ref ctx); Release(ref dev); Create();
    }
    static IntPtr Ptr(IntPtr blob) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Fn(blob, 3))(blob);
    static IntPtr Size(IntPtr blob) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)Fn(blob, 4))(blob);
    /// Compiling takes the processor seconds, so the result is kept next to the settings. The first 32 bytes say which source it was made from.
    IntPtr Shader(string file, string entry, bool vertex)
    {
        byte[] src, mark; using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream(file)) using (var m = new MemoryStream()) { r.CopyTo(m); src = m.ToArray(); }
        using (var h = SHA256.Create()) mark = h.ComputeHash(src);
        string path = Path.Combine(Store.Folder, "shaders", Path.GetFileNameWithoutExtension(file) + "-" + entry + ".bin");
        try
        {
            var kept = File.Exists(path) ? File.ReadAllBytes(path) : new byte[0];
            if (kept.Length > 32 && kept.Take(32).SequenceEqual(mark) && Load(kept, 32, vertex, out var s) >= 0) return s;     // Direct3D checks it, so a damaged file is just made again
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        int hr = D3DCompile(src, (IntPtr)src.Length, file, IntPtr.Zero, IntPtr.Zero, entry, vertex ? "vs_4_0" : "ps_4_0", 1 << 15, 0, out var code, out var err);
        if (hr < 0) throw new InvalidOperationException("Shader: " + (err == IntPtr.Zero ? hr.ToString("X8") : Marshal.PtrToStringAnsi(Ptr(err))));
        Release(ref err); var made = new byte[32 + (int)Size(code)]; mark.CopyTo(made, 0); Marshal.Copy(Ptr(code), made, 32, made.Length - 32); Release(ref code);
        Ok(Load(made, 32, vertex, out var fresh), file + " " + entry);
        try { Directory.CreateDirectory(Path.GetDirectoryName(path)); string t = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id; File.WriteAllBytes(t, made); File.Delete(path); File.Move(t, path); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }        // then it is compiled again next time
        return fresh;
    }
    int Load(byte[] code, int from, bool vertex, out IntPtr shader)
    {
        IntPtr s = IntPtr.Zero; int hr; fixed (byte* p = &code[from]) hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr*, int>)Fn(dev, vertex ? 12 : 15))(dev, (IntPtr)p, (IntPtr)(code.Length - from), IntPtr.Zero, &s);
        shader = s; return hr;
    }
    IntPtr Buffer(int size)
    {
        var d = new Buf { size = (size + 15) / 16 * 16, bind = 4 }; IntPtr p;
        Ok(((delegate* unmanaged[Stdcall]<IntPtr, Buf*, IntPtr, IntPtr*, int>)Fn(dev, 3))(dev, &d, IntPtr.Zero, &p), "Buffer"); return p;
    }
    static void Free(Target t) { Release(ref t.rtv); Release(ref t.tex); Release(ref t.staging); }
    Target For(int w, int h)
    {
        var t = targets.Find(x => x.w == w && x.h == h);
        if (t == null)
        {
            if (targets.Count >= 10) { targets.Sort((a, b) => a.used.CompareTo(b.used)); Free(targets[0]); targets.RemoveAt(0); }
            t = new Target { w = w, h = h }; IntPtr p;
            var make = (delegate* unmanaged[Stdcall]<IntPtr, Tex2D*, IntPtr, IntPtr*, int>)Fn(dev, 5);
            var d = new Tex2D { w = w, h = h, mips = 1, array = 1, format = 87, sampleCount = 1, bind = 0x20 };       // BGRA, render target
            Ok(make(dev, &d, IntPtr.Zero, &p), "Texture"); t.tex = p;
            d.usage = 3; d.bind = 0; d.cpu = 0x20000;                                                                  // staging, readable
            Ok(make(dev, &d, IntPtr.Zero, &p), "Readback texture"); t.staging = p;
            Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Fn(dev, 9))(dev, t.tex, IntPtr.Zero, &p), "Render target"); t.rtv = p;
            targets.Add(t);
        }
        t.used = ++clock; return t;
    }

    /// Fills the surface with one frame: the character, a hero's sparks, or the character in front of the sparks. `ox`, `oy` is the canvas point at the bottom left corner.
    public void Draw(RigFrame f, Surface to, float scale, float ox = 0, float oy = 0, List<Spark> sparks = null)
    {
        lock (this)
        {
            if (!Try(f, sparks, to, scale, ox, oy)) { Reset(); if (!Try(f, sparks, to, scale, ox, oy)) throw new InvalidOperationException("The graphics driver stopped responding"); }
        }
    }
    /// Lists what matters in each square: first the bones near it, then those whose shadow falls on it. A square without any is left out, so most of the picture costs nothing. Gives the number of squares, or -1 if there is no room for all of them.
    int Cut(Prim* pr, int n, ref Uniforms u, float w, float h, float side)
    {
        const float up = 2.1f; float scale = u.view.x, pixel = 1.5f / scale, melt = 0;       // the shader measures shadows with heights 2.1 times as large
        for (int i = 0; i < n; i++) melt = Math.Max(melt, pr[i].up.w);
        float reach = melt + u.p1.y + 3.5f + pixel;                            // how far bones melt into each other, the outline and the glow around it
        V3 Around(float ax, float ay, float bx, float by, float more) => new V3((ax + bx) / 2, (ay + by) / 2, (float)Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) / 2 + more);
        for (int i = 0; i < n; i++)
        {
            var q = pr[i]; float thick = Math.Max(q.a.w, q.b.w);
            near[i] = Around(q.a.x, q.a.y, q.b.x, q.b.y, thick + reach);
            cast[i] = Around(q.sh.x, q.sh.y * up, q.sh.z, q.sh.w * up, thick * 0.85f + 15 + up * pixel);
        }
        int found = 0, used = 0, count = 0;
        void Reached(V3[] all, float low, float high)
        {
            for (int i = 0; i < n; i++) { var q = all[i]; float off = Math.Max(Math.Max(low - q.y, q.y - high), 0); if (off < q.z) row[found++] = new V3(i, q.x, (float)Math.Sqrt(q.z * q.z - off * off)); }
        }
        for (int j = 0; j * side * scale < h; j++)
        {
            float y = j * side; found = 0; Reached(near, y, y + side); int bones = found; Reached(cast, y * up, (y + side) * up);
            for (int i = 0; found > 0 && i * side * scale < w; i++)
            {
                float x = i * side; int from = used, close = used; if (used + found > Entries) return -1;
                for (int k = 0; k < found; k++) if (row[k].y + row[k].z > x && row[k].y - row[k].z < x + side) { list[used++] = (uint)row[k].x; if (k < bones) close = used; }
                if (used == from) continue; if (count == Squares) return -1;
                tiles[count++] = new Tile { box = new V4(i * side * scale / w * 2 - 1, j * side * scale / h * 2 - 1, (i + 1) * side * scale / w * 2 - 1, (j + 1) * side * scale / h * 2 - 1), from = (uint)from, near = (uint)close, to = (uint)used };
            }
        }
        return count;
    }
    bool Try(RigFrame f, List<Spark> sparks, Surface to, float scale, float ox, float oy)
    {
        Target t; try { t = For(to.w, to.h); } catch (InvalidOperationException) { return false; }
        IntPtr rtv = t.rtv; float* clear = stackalloc float[] { 0, 0, 0, 0 };
        var v = new Viewport { w = to.w, h = to.h, max = 1 };
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr, void>)Fn(ctx, 33))(ctx, 1, &rtv, IntPtr.Zero);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, void>)Fn(ctx, 50))(ctx, rtv, clear);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, Viewport*, void>)Fn(ctx, 44))(ctx, 1, &v);
        var mix = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, uint, void>)Fn(ctx, 35);
        if (sparks != null) { mix(ctx, blend, null, 0xffffffff); Sparks(sparks, new V4(ox, oy, to.w / scale, to.h / scale)); }
        if (f != null)
        {
            var u = f.u; int n = Math.Min(Bones, f.prims.Count);
            u.view.x = scale; u.view.y = to.h; u.view.z = n; u.headC.x -= ox; u.headC.y -= oy;
            Prim* pr = stackalloc Prim[Bones];
            for (int i = 0; i < n; i++)
            {
                var q = f.prims[i];
                q.a.x -= ox; q.a.y -= oy; q.b.x -= ox; q.b.y -= oy; q.sh.x -= ox; q.sh.y -= oy; q.sh.z -= ox; q.sh.w -= oy; pr[i] = q;
            }
            int squares = -1; for (float side = 12; squares < 0; side *= 1.5f) squares = Cut(pr, n, ref u, to.w, to.h, side);
            var update = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, void*, uint, uint, void>)Fn(ctx, 48);
            update(ctx, cbU, 0, IntPtr.Zero, &u, 0, 0); update(ctx, cbP, 0, IntPtr.Zero, pr, 0, 0); fixed (uint* p = list) update(ctx, cbL, 0, IntPtr.Zero, p, 0, 0); fixed (Tile* p = tiles) update(ctx, cbT, 0, IntPtr.Zero, p, 0, 0);
            IntPtr* cbs = stackalloc IntPtr[4]; cbs[0] = cbU; cbs[1] = cbP; cbs[2] = cbL; cbs[3] = cbT;
            ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)Fn(ctx, 24))(ctx, 5);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Fn(ctx, 11))(ctx, vs, IntPtr.Zero, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Fn(ctx, 9))(ctx, ps, IntPtr.Zero, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Fn(ctx, 7))(ctx, 3, 1, cbs + 3);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Fn(ctx, 16))(ctx, 0, 3, cbs);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)Fn(ctx, 21))(ctx, 4, (uint)squares, 0, 0);
        }
        if (sparks != null) mix(ctx, IntPtr.Zero, null, 0xffffffff);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Fn(ctx, 47))(ctx, t.staging, t.tex);
        Mapped m;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Fn(ctx, 14))(ctx, t.staging, 0, 1, 0, &m) < 0) return false;
        for (int y = 0; y < to.h; y++) System.Buffer.MemoryCopy((byte*)m.data + y * m.row, (byte*)to.bits + y * to.w * 4, to.w * 4, to.w * 4);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Fn(ctx, 15))(ctx, t.staging, 0);
        return true;
    }
    const int Batch = 256;
    void Sparks(List<Spark> l, V4 view)
    {
        if (l.Count == 0) return;
        if (sparkVs == IntPtr.Zero) sparkVs = Shader("sparks.hlsl", "vs", true); if (sparkPs == IntPtr.Zero) sparkPs = Shader("sparks.hlsl", "fs", false); if (cbS == IntPtr.Zero) cbS = Buffer(16 + Batch * sizeof(Spark));
        V4* data = stackalloc V4[1 + Batch * 3]; data[0] = view; var to = (Spark*)(data + 1); IntPtr cb = cbS;
        ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)Fn(ctx, 24))(ctx, 5);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Fn(ctx, 11))(ctx, sparkVs, IntPtr.Zero, 0);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, void>)Fn(ctx, 9))(ctx, sparkPs, IntPtr.Zero, 0);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Fn(ctx, 7))(ctx, 0, 1, &cb);
        for (int from = 0; from < l.Count; from += Batch)
        {
            int n = Math.Min(Batch, l.Count - from); for (int i = 0; i < n; i++) to[i] = l[from + i];
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, void*, uint, uint, void>)Fn(ctx, 48))(ctx, cbS, 0, IntPtr.Zero, data, 0, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)Fn(ctx, 21))(ctx, 4, (uint)n, 0, 0);
        }
    }
}
