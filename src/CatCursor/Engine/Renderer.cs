using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

/// A picture in memory that both the GPU copy and GDI+ can write to. Premultiplied, top row first.
sealed class Surface : IDisposable
{
    public readonly int w, h; public readonly IntPtr bits, dc; public readonly Bitmap bmp;
    readonly IntPtr dib, old;
    // Live rendering consumes the frame synchronously. Cached poses copy their own primitives.
    RigFrame? liveFrame;
    internal RigFrame LiveFrame => liveFrame ??= new RigFrame();
    public Surface(int w, int h)
    {
        this.w = w; this.h = h; dc = Native.CreateCompatibleDC(IntPtr.Zero);
        var bi = new Native.BITMAPINFO { size = 40, w = w, h = -h, planes = 1, bpp = 32 };
        dib = Native.CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) throw new InvalidOperationException("Windows could not make a picture of " + w + " x " + h);
        old = Native.SelectObject(dc, dib); bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
    }
    public unsafe void Clear() { var p = (uint*)bits; for (int i = 0; i < w * h; i++) p[i] = 0; }
    public void Dispose() { bmp.Dispose(); Native.SelectObject(dc, old); Native.DeleteObject(dib); Native.DeleteDC(dc); }
}

/// Model preparation for the editor and desktop surfaces.
sealed unsafe partial class Renderer
{
    static Renderer? shared; static readonly object gate = new object();
    public static Renderer Shared { get { lock (gate) return shared ?? (shared = new Renderer()); } }

    ulong deviceGeneration;
    [StructLayout(LayoutKind.Sequential)] struct Viewport { public float x, y, w, h, min, max; }

    static void Ok(int hr, string what) { if (hr < 0) throw new InvalidOperationException(what + " failed (0x" + hr.ToString("X8") + ")"); }

    Renderer() { Create(); }
    void Create()
    {
        try { EnsureGraphics(); }
        catch
        {
            ReleaseGraphics();
            throw;
        }
    }

    void EnsureGraphics()
    {
        if (!HasDirect12())
            ThrowDirect12Failure();
    }

    void Reset()        // the graphics driver was updated or crashed: start over
    {
        ReleaseGraphics();
        Create();
    }

    void ReleaseGraphics()
    {
        ReleaseDirect12();
        deviceGeneration++;
    }
    /// Fills the surface with one frame. `ox`, `oy` is the canvas point at the bottom left corner.
    public void Draw(RigFrame f, Surface to, float scale, float ox = 0, float oy = 0, Composition? output = null, bool effects = false, float opacity = 1)
    {
        lock (this)
        {
            EnsureGraphics();
            nint surface = output?.GetSurface(this, to) ?? 0;
            if (Present12(f, to, scale, ox, oy, surface))
                output?.Commit(to, effects, opacity);
        }
    }
    // Keep this layout in sync with Prim in cat.hlsl. The axis and taper
    // depend only on the two ends of the bone, never on the pixel being shaded.
    [StructLayout(LayoutKind.Sequential)]
    struct GpuPrim
    {
        public Prim bone;
        public V4 body, shadow, lengths;
    }

    static V4 Cone(float dx, float dy, float dr, out float length, out float inverseSquared)
    {
        float squared = dx * dx + dy * dy;
        inverseSquared = 1f / Math.Max(squared, 1e-3f);
        // A zero length tells the shader to use the two disks directly.
        if (squared <= dr * dr + 1e-4f) { length = 0; return default; }
        length = (float)Math.Sqrt(squared);
        float inv = 1f / length, s = dr * inv;
        return new V4(dx * inv, dy * inv, s, (float)Math.Sqrt(Math.Max(0, 1 - s * s)));
    }

    // Clip the full-screen triangle to the cat and its shadow. The pixel shader
    // uses absolute SV_Position, so this preserves the sample grid and AA.
    static Viewport DrawingArea(GpuPrim* parts, int count, Surface to, float scale, ref Uniforms u)
    {
        float blend = 0;
        for (int i = 0; i < count; i++) blend = Math.Max(blend, parts[i].bone.up.w);
        // The smooth union expands by at most the largest blend radius. Include
        // the outline, 3.5-unit halo and half the AA width from cat.hlsl.
        float pad = blend + Math.Max(0, u.p1.y) + Math.Max(3.5f, 0.65f / scale);
        float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
        var box = new V4(left, bottom, right, top);
        void Include(V4 p, float sx, float sy)
        {
            // The shader scales the shadow by 0.85, compresses Y by 2.1,
            // smooths with a radius of 6 and fades out over another 9 units.
            float body = p.w + pad, shadow = 0.85f * p.w + 15;
            left = Math.Min(left, p.x - body);
            bottom = Math.Min(bottom, p.y - body);
            right = Math.Max(right, p.x + body);
            top = Math.Max(top, p.y + body);
            box.x = Math.Min(box.x, sx - shadow);
            box.y = Math.Min(box.y, sy - shadow / 2.1f);
            box.z = Math.Max(box.z, sx + shadow);
            box.w = Math.Max(box.w, sy + shadow / 2.1f);
        }
        for (int i = 0; i < count; i++)
        {
            var p = parts[i].bone;
            Include(p.a, p.sh.x, p.sh.y);
            Include(p.b, p.sh.z, p.sh.w);
        }
        u.shadowBounds = box;
        if (u.p3.x > 0)
        {
            left = Math.Min(left, box.x); bottom = Math.Min(bottom, box.y);
            right = Math.Max(right, box.z); top = Math.Max(top, box.w);
        }
        // Leave an extra pixel for subpixel samples and fwidth neighbours.
        float x = Math.Max(0, (float)Math.Floor(left * scale) - 1);
        float y = Math.Max(0, to.h - (float)Math.Ceiling(top * scale) - 1);
        float w = Math.Min(to.w, (float)Math.Ceiling(right * scale) + 1) - x;
        float h = Math.Min(to.h, to.h - (float)Math.Floor(bottom * scale) + 1) - y;
        if (!(w > 0 && h > 0)) return new Viewport { w = to.w, h = to.h, max = 1 };
        return new Viewport { x = x, y = y, w = w, h = h, max = 1 };
    }

    internal bool Present12(RigFrame frame, Surface canvas, float scale, float ox, float oy, nint surface) =>
        DrawTarget(frame, canvas, scale, ox, oy, surface, DirectVariant.Base).w > 0;

    static Rectangle ViewportBounds(Viewport v) => new Rectangle((int)v.x, (int)v.y, (int)v.w, (int)v.h);

    Viewport DrawTarget(RigFrame f, Surface to, float scale, float ox, float oy,
        nint surface, DirectVariant variant, RunCache? cache = null, in PreviewCard card = default
        )
    {
        var u = f.u; int n = Math.Min(100, f.prims.Count);
        u.view.x = scale; u.view.y = to.h; u.view.z = n; u.headC.x -= ox; u.headC.y -= oy;
        GpuPrim* pr = stackalloc GpuPrim[100];
        for (int i = 0; i < n; i++)
        {
            var q = f.prims[i];
            q.a.x -= ox; q.a.y -= oy; q.b.x -= ox; q.b.y -= oy; q.sh.x -= ox; q.sh.y -= oy; q.sh.z -= ox; q.sh.w -= oy;
            pr[i].bone = q;
            pr[i].body = Cone(q.b.x - q.a.x, q.b.y - q.a.y, q.a.w - q.b.w, out float body, out float invSq);
            pr[i].shadow = Cone(q.sh.z - q.sh.x, q.sh.w * 2.1f - q.sh.y * 2.1f, q.a.w * 0.85f - q.b.w * 0.85f, out float shadow, out _);
            pr[i].lengths = new V4(body, shadow, invSq, 0);
        }
        var v = DrawingArea(pr, n, to, scale, ref u);
        var origin = Point.Empty;
        nint page = cache == null ? 0 : cache.Reserve(this, ViewportBounds(v), out origin);
        return DrawDirect12(surface, to, v, &u, pr, n, variant, page, origin, in card) ? v : default;
    }

}
