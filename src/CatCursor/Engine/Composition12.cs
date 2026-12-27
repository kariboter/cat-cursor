using System.Runtime.InteropServices;

sealed unsafe partial class Renderer
{
    public sealed class Composition(nint window) : IDisposable
    {
        private static readonly Guid DeviceId = new("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
        private static void* Fn(nint instance, int slot) => (*(void***)instance)[slot];

        private static void Release(ref nint instance)
        {
            if (instance == 0)
                return;
            Marshal.Release(instance);
            instance = 0;
        }

        private Renderer? owner;
        private nint device, target, root, extra, group;
        private nint body, decorations, decorationSwapChain;
        private bool attached, dirty, disposed;
        private float alpha = -1;
        private int width, height;

        [DllImport("dcomp.dll", ExactSpelling = true)]
        private static extern int DCompositionCreateDevice2(nint renderingDevice, in Guid iid, out nint device);

        public bool Resizing(Surface canvas) => canvas.w != width || canvas.h != height;

        // Called with the renderer lock held, on the HWND's owner thread.
        internal nint GetSurface(Renderer renderer, Surface canvas)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (owner is null)
            {
                owner = renderer;
                Open();
            }
            else if (!ReferenceEquals(owner, renderer))
            {
                throw new InvalidOperationException("The composition renderer changed.");
            }

            if (body != 0 && !Resizing(canvas))
                return body;

            nint replacement = renderer.CreateSurface12(canvas.w, canvas.h, out nint swapChain);
            try
            {
                Ok(Set(root, 15, swapChain), "Set body content");
                if (attached)
                    Ok(Set(extra, 15, 0), "Clear effects content");
            }
            catch
            {
                renderer.DestroySurface12(replacement);
                throw;
            }

            nint oldBody = body;
            nint oldDecorations = decorations;
            body = replacement;
            decorations = decorationSwapChain = 0;
            attached = false;
            width = canvas.w;
            height = canvas.h;
            dirty = true;

            if (oldBody != 0)
                renderer.DestroySurface12(oldBody);
            if (oldDecorations != 0)
                renderer.DestroySurface12(oldDecorations);
            return body;
        }

        internal void Commit(Surface canvas, bool effects, float opacity)
        {
            Renderer renderer = owner ?? throw new InvalidOperationException("The body surface is not prepared.");
            if (effects)
            {
                if (decorations == 0)
                    decorations = renderer.CreateSurface12(width, height, out decorationSwapChain);
                if (renderer.Upload12(decorations, canvas.bits) && !attached)
                {
                    Ok(Set(extra, 15, decorationSwapChain), "Set effects content");
                    attached = dirty = true;
                }
            }
            else if (attached)
            {
                Ok(Set(extra, 15, 0), "Clear effects content");
                attached = false;
                dirty = true;
            }

            if (opacity != alpha)
            {
                Ok(((delegate* unmanaged[Stdcall]<nint, float, int>)Fn(group, 4))(group, opacity), "SetOpacity");
                alpha = opacity;
                dirty = true;
            }

            if (dirty)
            {
                Ok(Call(device, 3), "DirectComposition Commit");
                dirty = false;
            }
        }

        private void Open()
        {
            // The desktop device consumes DXGI swap chains. It never creates or draws DComp surfaces.
            Ok(DCompositionCreateDevice2(0, in DeviceId, out device), "DCompositionCreateDevice2");
            nint createdTarget;
            Ok(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Fn(device, 6))
                (device, window, 1, &createdTarget), "CreateTargetForHwnd");
            target = createdTarget;
            root = CreateObject(7);
            extra = CreateObject(7);
            group = CreateObject(23);
            Ok(Set(target, 3, root), "SetRoot");
            Ok(Set(root, 10, group), "SetEffect");
            Ok(((delegate* unmanaged[Stdcall]<nint, nint, int, nint, int>)Fn(root, 16))
                (root, extra, 1, 0), "Add effects visual");
        }

        // Slots are from IDCompositionDevice, IDCompositionVisual and related SDK interfaces.
        private nint CreateObject(int slot)
        {
            nint result;
            Ok(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Fn(device, slot))(device, &result),
                "Create DirectComposition object");
            return result;
        }

        private static int Call(nint obj, int slot) =>
            ((delegate* unmanaged[Stdcall]<nint, int>)Fn(obj, slot))(obj);

        private static int Set(nint obj, int slot, nint value) =>
            ((delegate* unmanaged[Stdcall]<nint, nint, int>)Fn(obj, slot))(obj, value);

        public void Dispose()
        {
            if (owner is not { } renderer)
            {
                disposed = true;
                return;
            }

            lock (renderer)
            {
                if (disposed)
                    return;
                disposed = true;
                if (target != 0)
                {
                    Set(target, 3, 0);
                    Call(device, 3);
                }
                Release(ref group);
                Release(ref extra);
                Release(ref root);
                Release(ref target);
                Release(ref device);

                try
                {
                    if (decorations != 0)
                        renderer.DestroySurface12(decorations);
                }
                finally
                {
                    if (body != 0)
                        renderer.DestroySurface12(body);
                }
            }
        }
    }
}
