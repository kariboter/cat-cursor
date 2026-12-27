using System.Runtime.InteropServices;
using System.Drawing;

sealed unsafe partial class Renderer
{
    private enum DirectVariant { Base, Preview, Motion }

    private const int CreatedNoInstance = unchecked((int)0x80004005);
    private const int ShaderResourceMissing = unchecked((int)0x80070714);
    private const int StillDrawing = unchecked((int)0x887A000A);

    private static readonly string? DirectLog = Environment.GetEnvironmentVariable("CAT_CURSOR_D3D_LOG");
    private static readonly object DirectLogLock = new();
    private static readonly Lazy<byte[]?[]> DirectShaders = new(() =>
        [ReadDirectShader("cat.vs.dxil"), ReadDirectShader("cat.ps.dxil"), ReadDirectShader("cat.preview.ps.dxil"), ReadDirectShader("cat.motion.ps.dxil")]);
    private static int rendererCount;
    private readonly int rendererNumber = Interlocked.Increment(ref rendererCount);

    private nint direct12;
    private bool triedDirect12;
    private int direct12Draws, direct12Busy;
    private int direct12Failure = CreatedNoInstance;
    private int directSdk, directShaderModel;

    // The host calls this after its desktop worker has exited and released all surfaces and pages.
    internal static void ReleaseDesktopGraphics()
    {
        lock (gate)
        {
            if (shared is null)
                return;
            lock (shared)
                shared.ReleaseGraphics();
            shared = null;
        }
    }

    internal static void CheckDesktopGraphics()
    {
        var renderer = Shared;
        lock (renderer)
            renderer.EnsureGraphics();
    }

    private bool HasDirect12()
    {
        if (triedDirect12)
            return direct12 != 0;

        triedDirect12 = true;
        try
        {
            var shaders = DirectShaders.Value;
            if (shaders[0] is not { Length: > 0 } vertex || shaders[1] is not { Length: > 0 } basePixel ||
                shaders[2] is not { Length: > 0 } preview || shaders[3] is not { Length: > 0 } motion)
            {
                RecordDirectFailure("dxil-missing", DirectVariant.Base, ShaderResourceMissing);
                return false;
            }

            fixed (byte* vsBytes = vertex, psBytes = basePixel, previewBytes = preview, motionBytes = motion)
            {
                nint instance = 0;
                int result = Native12.CatCreateV2(vsBytes, vertex.Length, psBytes, basePixel.Length,
                    previewBytes, preview.Length, motionBytes, motion.Length, &instance);
                if (result == 0 && instance != 0)
                {
                    direct12 = instance;
                    int sdk = 0, shaderModel = 0;
                    if (Native12.CatGetRuntime(direct12, &sdk, &shaderModel) == 0)
                    {
                        directSdk = sdk;
                        directShaderModel = shaderModel;
                    }
                    LogDirect("created", DirectVariant.Base, 0);
                    return true;
                }

                if (instance != 0)
                    Native12.CatDestroy(instance);
                RecordDirectFailure("create-failed", DirectVariant.Base, result == 0 ? CreatedNoInstance : result);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            RecordDirectFailure("load-failed", DirectVariant.Base, error.HResult);
        }
        return false;
    }

    internal nint CreateSurface12(int width, int height, out nint swapChain)
    {
        EnsureGraphics();
        Ok(Native12.CatCreateSurface(direct12, width, height, out var surface, out swapChain), "D3D12 composition swap chain");
        return surface;
    }

    internal void DestroySurface12(nint surface) => Native12.CatDestroySurface(surface);

    internal bool Upload12(nint surface, nint pixels) =>
        Submitted(Native12.CatUpload(direct12, surface, pixels), DirectVariant.Base, "effects");

    internal bool CanSubmit12() =>
        Submitted(Native12.CatCanSubmit(direct12), DirectVariant.Preview, "check");

    private bool Replay12(nint surface, nint page, Point origin, Rectangle bounds) =>
        Submitted(Native12.CatReplay(direct12, surface, page, origin.X, origin.Y,
            bounds.X, bounds.Y, bounds.Width, bounds.Height), DirectVariant.Motion, "replay");

    // Appended to b0 for the editor only. Keep the order in sync with cat.hlsl.
    [StructLayout(LayoutKind.Sequential)]
    internal struct PreviewCard
    {
        public V4 top, bottom, halo, sparkle, shine, transform, clip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PreviewUniforms
    {
        public Uniforms pet;
        public PreviewCard card;
    }

    private bool DrawDirect12(nint surface, Surface canvas, Viewport viewport, Uniforms* uniforms,
        GpuPrim* parts, int count, DirectVariant variant, nint page, Point origin, in PreviewCard card)
    {
        if (count == 0)
            throw new InvalidOperationException("The pet has no geometry to render.");

        PreviewUniforms preview;
        void* data = uniforms;
        int bytes = sizeof(Uniforms);
        if (variant == DirectVariant.Preview)
        {
            preview.pet = *uniforms;
            preview.card = card;
            preview.card.clip = new V4(viewport.x, viewport.y, viewport.x + viewport.w, viewport.y + viewport.h);
            data = &preview;
            bytes = sizeof(PreviewUniforms);
            viewport = new Viewport { w = canvas.w, h = canvas.h, max = 1 };
        }

        int result = Native12.CatDraw(direct12, surface, canvas.w, canvas.h,
            (int)viewport.x, (int)viewport.y, (int)viewport.w, (int)viewport.h,
            data, bytes, parts, count * sizeof(GpuPrim), (int)variant,
            surface == 0 ? canvas.bits : 0, page, origin.X, origin.Y);
        if (!Submitted(result, variant, "draw"))
        {
            if (surface == 0)
                throw new InvalidOperationException("Timed out while drawing the pet bitmap.");
            return false;
        }
        LogFirstDraw(variant);
        return true;
    }

    private bool Submitted(int result, DirectVariant variant, string operation)
    {
        if (result == StillDrawing)
        {
            int bit = 1 << (int)variant;
            if ((direct12Busy & bit) == 0)
            {
                direct12Busy |= bit;
                LogDirect("busy", variant, result);
            }
            return false;
        }
        if (result < 0)
        {
            RecordDirectFailure(operation + "-failed", variant, result);
            ThrowDirect12Failure();
        }
        return true;
    }

    private void DestroyDirect12()
    {
        if (direct12 == 0)
            return;

        nint instance = direct12;
        direct12 = 0;
        Native12.CatDestroy(instance);
    }

    private void ReleaseDirect12()
    {
        DestroyDirect12();
        triedDirect12 = false;
        direct12Draws = direct12Busy = 0;
        directSdk = directShaderModel = 0;
        direct12Failure = CreatedNoInstance;
    }

    private void RecordDirectFailure(string stage, DirectVariant variant, int result)
    {
        direct12Failure = result;
        LogDirect(stage, variant, result);
    }

    private void ThrowDirect12Failure() => throw new InvalidOperationException($"Direct3D 12/DXIL is unavailable (0x{direct12Failure:X8}).");

    private void LogFirstDraw(DirectVariant variant)
    {
        if (string.IsNullOrEmpty(DirectLog))
            return;

        int bit = 1 << (int)variant;
        if ((direct12Draws & bit) != 0)
            return;

        direct12Draws |= bit;
        LogDirect("submitted", variant, 0);
    }

    private void LogDirect(string stage, DirectVariant variant, int result)
    {
        if (string.IsNullOrEmpty(DirectLog))
            return;

        try
        {
            string model = directShaderModel == 0 ? "unknown" : $"{directShaderModel >> 4}.{directShaderModel & 0xF}";
            lock (DirectLogLock)
                File.AppendAllText(DirectLog, $"renderer={rendererNumber} generation={deviceGeneration} backend=d3d12 stage={stage} variant={variant.ToString().ToLowerInvariant()} sm={model} sdk={directSdk} hr=0x{result:X8}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }

    private static byte[]? ReadDirectShader(string name)
    {
        using var resource = typeof(Renderer).Assembly.GetManifestResourceStream(name);
        if (resource is null)
            return null;

        var bytes = new byte[resource.Length];
        resource.ReadExactly(bytes);
        return bytes;
    }

    // The versioned factory rejects older binaries before any other ABI is called.
    private static class Native12
    {
        private const string Library = "CatD3D12.dll";
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatCreateV2(byte* vs, int vsBytes, byte* ps, int psBytes,
            byte* preview, int previewBytes, byte* motion, int motionBytes, nint* instance);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatGetRuntime(nint instance, int* sdk, int* shaderModel);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern void CatDestroy(nint instance);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatCreateSurface(nint instance, int width, int height, out nint surface, out nint swapChain);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern void CatDestroySurface(nint surface);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatCanSubmit(nint instance);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatDraw(nint instance, nint surface, int width, int height,
            int x, int y, int w, int h, void* uniforms, int uniformBytes, void* prims, int primBytes,
            int variant, nint bitmap, nint page, int pageX, int pageY);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatUpload(nint instance, nint surface, nint pixels);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatCreatePage(nint instance, int width, int height, out nint page);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern void CatDestroyPage(nint page);
        [DllImport(Library, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
        internal static extern int CatReplay(nint instance, nint surface, nint page,
            int pageX, int pageY, int x, int y, int width, int height);
    }
}
