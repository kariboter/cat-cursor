using System.Drawing;
using System.Numerics;

sealed unsafe partial class Renderer
{
    /// <summary>Reuses compatible desktop run frames in a D3D12 atlas.</summary>
    internal sealed class RunCache : IDisposable
    {
        private const int ByteLimit = 12 * 1024 * 1024;
        private const int PageBudget = 1024 * 1024;
        private const int TextureAllocationAlignment = 64 * 1024;
        private const int EntryLimit = 128;
        private const int MinimumCycleEntries = 24;

        private readonly List<RunFrame> frames = new();
        private readonly List<AtlasPage> pages = new();
        private Renderer? renderer;
        private ulong generation;
        private CacheFormat format;
        private ulong lastUse;
        private bool textureAllocationFailed;
        private bool disposed;

        internal long CacheHits { get; private set; }
        internal long CacheMisses { get; private set; }
        internal long AdaptiveFrames { get; private set; }
        internal int CachedFrames => frames.Count;
        internal int CachedBytes { get; private set; }

        internal bool TryDraw(Surface canvas, Animator a, Style style, float scale, float cropX, float cropY,
            Composition output, float opacity, bool cacheRun, bool adaptiveAA)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (a.act != Act.run || style.animal == Animal.picture || Effects.Active(a) || (!cacheRun && !adaptiveAA))
                return false;

            bool cache = cacheRun && a.t >= .25f && MathF.Abs(a.turnRate) <= .45f && MathF.Abs(a.push) <= .12f &&
                a.pose.eyeOpen >= .98f;
            if (!cache && !adaptiveAA)
                return false;

            var current = renderer ??= Shared;
            lock (current)
            {
                current.EnsureGraphics();

                if (generation != current.deviceGeneration)
                {
                    ReleaseResources();
                    generation = current.deviceGeneration;
                }

                var newFormat = new CacheFormat(canvas.w, canvas.h, scale, new StyleKey(style));
                if (format != newFormat)
                {
                    ClearFrames();
                    textureAllocationFailed = false;
                    format = newFormat;
                }

                bool adaptive = adaptiveAA;
                nint surface = output.GetSurface(current, canvas);
                float heading = a.heading + a.spin;
                RigFrame live = Rig.Build(a.pose, style, heading, a.eyes, -1, a.time, scratch: canvas.LiveFrame, bones: false);
                if (cache)
                {
                    // The overlay still moves to its exact integer position. Use the center of
                    // its fractional pixel interval for reusable fast frames (at most half a pixel).
                    cropX = CenterCrop(cropX, scale);
                    cropY = CenterCrop(cropY, scale);
                }
                var key = new FrameKey(a.phase, heading, cropX, cropY, adaptive);
                if (cache)
                {
                    int hit = FindFrame(key, live, scale);
                    if (hit >= 0)
                    {
                        RunFrame entry = frames[hit];
                        if (!current.Replay12(surface, entry.Page.Texture, entry.Page.Origin(entry.Slot), entry.Bounds))
                            return true;
                        output.Commit(canvas, false, opacity);
                        entry.Page.LastUse = ++lastUse;
                        frames.RemoveAt(hit);
                        frames.Add(entry);
                        CacheHits++;
                        if (adaptive) AdaptiveFrames++;
                        return true;
                    }
                    CacheMisses++;
                }

                try
                {
                    var viewport = current.DrawTarget(live, canvas, scale, cropX, cropY, surface,
                        adaptive ? DirectVariant.Motion : DirectVariant.Base, cache ? this : null);
                    if (viewport.w == 0)
                        return true;
                    if (reservation is { } page)
                    {
                        frames.Add(new RunFrame(key, page, reservedSlot, ViewportBounds(viewport),
                            new CachedPose(live, reusableParts)));
                        page.LastUse = ++lastUse;
                        reservation = null;
                    }
                    output.Commit(canvas, false, opacity);
                }
                finally
                {
                    // A busy Present may follow a queued atlas copy. Never publish that slot as a hit.
                    reservation?.ReturnSlot(reservedSlot);
                    reservation = null;
                    reusableParts = null;
                }
                if (adaptive) AdaptiveFrames++;
                return true;
            }
        }

        private static float CenterCrop(float crop, float scale) => (MathF.Ceiling(crop * scale) - .5f) / scale;

        private int FindFrame(FrameKey key, RigFrame live, float scale)
        {
            for (int index = frames.Count - 1; index >= 0; index--)
            {
                RunFrame candidate = frames[index];
                float phaseDelta = MathF.Abs(candidate.Key.Phase - key.Phase);
                if (candidate.Key.Adaptive != key.Adaptive || MathF.Min(phaseDelta, 1 - phaseDelta) > .025f ||
                    MathF.Abs(M.wrapAngle(candidate.Key.Heading - key.Heading)) > .025f)
                    continue;

                float dx = key.CropX - candidate.Key.CropX;
                float dy = key.CropY - candidate.Key.CropY;
                if (MatchesPose(live, candidate.Pose, dx, dy, 1.35f / scale))
                    return index;
            }
            return -1;
        }

        // Check the projected pose, including the independent tail animation and foot shadows.
        private static bool MatchesPose(RigFrame live, CachedPose cached, float dx, float dy, float tolerance)
        {
            if (live.prims.Count != cached.Count ||
                !PointMatches(live.u.headC, cached.HeadCenter, dx, dy, tolerance * .65f) ||
                !PointMatches(live.u.headF, cached.HeadForward, 0, 0, .025f) ||
                !PointMatches(live.u.headL, cached.HeadLeft, 0, 0, .025f) ||
                !PointMatches(live.u.headU, cached.HeadUp, 0, 0, .025f) ||
                MathF.Abs(live.u.p1.w - cached.EyeOpen) > .015f ||
                MathF.Abs(live.u.p2.x - cached.Mouth) > .015f)
                return false;

            for (int index = 0; index < live.prims.Count; index++)
            {
                Prim current = live.prims[index], old = cached.Parts[index];
                float partTolerance = (Part)current.info.x == Part.tail ? tolerance * 1.3f : tolerance;
                if (!PointMatches(current.a, old.a, dx, dy, partTolerance) ||
                    !PointMatches(current.b, old.b, dx, dy, partTolerance) ||
                    !PointMatches(current.sh, old.sh, dx, dy, partTolerance, dx, dy) ||
                    !PointMatches(current.up, old.up, 0, 0, .05f) ||
                    !PointMatches(current.info, old.info, 0, 0, .001f))
                    return false;
            }
            return true;
        }

        private static bool PointMatches(V4 live, V4 cached, float dx, float dy, float tolerance, float dz = 0, float dw = 0) =>
            MathF.Abs(live.x - cached.x - dx) <= tolerance && MathF.Abs(live.y - cached.y - dy) <= tolerance &&
            MathF.Abs(live.z - cached.z - dz) <= tolerance && MathF.Abs(live.w - cached.w - dw) <= tolerance;

        private AtlasPage? reservation;
        private int reservedSlot;
        private Prim[]? reusableParts;

        // Reserve before recording commands so a miss can populate the atlas in the same submission.
        internal nint Reserve(Renderer current, Rectangle bounds, out Point origin)
        {
            origin = default;
            int tileWidth = Align(bounds.Width, 32), tileHeight = Align(bounds.Height, 32);
            long tileBytes = (long)tileWidth * tileHeight * 4;
            if (tileBytes <= 0 || tileBytes > ByteLimit / MinimumCycleEntries)
                return 0;

            var plan = new AtlasPlan(tileWidth, tileHeight);
            AtlasPage? page = FindPage(bounds);
            Prim[]? parts = null;
            if (frames.Count == EntryLimit)
            {
                int index = page is null ? Math.Max(0, FindOldestCompatible(bounds)) : 0;
                AtlasPage evicted = frames[index].Page;
                parts = EvictFrame(index);
                if (page is null && evicted.Fits(bounds))
                    page = evicted;
            }
            if (page is null && (textureAllocationFailed || CachedBytes + plan.Bytes > ByteLimit))
            {
                int index = FindOldestCompatible(bounds);
                if (index >= 0)
                {
                    page = frames[index].Page;
                    var recycled = EvictFrame(index);
                    parts ??= recycled;
                }
            }
            if (page is null)
            {
                if (textureAllocationFailed)
                    return 0;
                while (CachedBytes + plan.Bytes > ByteLimit)
                    EvictPage(ref parts);

                page = CreatePage(current, plan);
                if (page is null)
                {
                    textureAllocationFailed = true;
                    return 0;
                }
            }

            frames.EnsureCapacity(frames.Count + 1);
            reusableParts = parts;
            reservedSlot = page.TakeSlot();
            reservation = page;
            origin = page.Origin(reservedSlot);
            return page.Texture;
        }

        private AtlasPage? FindPage(Rectangle bounds)
        {
            AtlasPage? best = null;
            foreach (AtlasPage page in pages)
            {
                if (page.HasSpace && page.Fits(bounds) && (best is null || page.TileArea < best.TileArea))
                    best = page;
            }
            return best;
        }

        private AtlasPage? CreatePage(Renderer current, AtlasPlan plan)
        {
            pages.EnsureCapacity(pages.Count + 1);
            var page = new AtlasPage(plan);
            if (Native12.CatCreatePage(current.direct12, plan.Width, plan.Height, out page.Texture) < 0 || page.Texture == 0)
                return null;
            pages.Add(page);
            CachedBytes += plan.Bytes;
            return page;
        }

        private Prim[] EvictFrame(int index)
        {
            RunFrame entry = frames[index];
            frames.RemoveAt(index);
            entry.Page.ReturnSlot(entry.Slot);
            return entry.Pose.Parts;
        }

        private int FindOldestCompatible(Rectangle bounds)
        {
            for (int i = 0; i < frames.Count; i++)
                if (frames[i].Page.Fits(bounds))
                    return i;
            return -1;
        }

        private void EvictPage(ref Prim[]? parts)
        {
            AtlasPage oldest = pages[0];
            foreach (AtlasPage page in pages)
                if (page.LastUse < oldest.LastUse)
                    oldest = page;

            for (int i = frames.Count - 1; i >= 0; i--)
            {
                if (frames[i].Page != oldest)
                    continue;
                var recycled = EvictFrame(i);
                parts ??= recycled;
            }
            pages.Remove(oldest);
            CachedBytes -= oldest.Plan.Bytes;
            Native12.CatDestroyPage(oldest.Texture);
        }

        private static int Align(int value, int alignment) => (value + alignment - 1) & ~(alignment - 1);

        private readonly struct AtlasPlan
        {
            internal readonly int TileWidth, TileHeight, Width, Height, Columns, Capacity, Bytes;

            internal AtlasPlan(int tileWidth, int tileHeight)
            {
                TileWidth = tileWidth;
                TileHeight = tileHeight;
                int slots = Math.Clamp(PageBudget / (tileWidth * tileHeight * 4), 1, 16);
                Columns = Math.Clamp((int)Math.Sqrt((double)slots * tileHeight / tileWidth), 1, slots);
                int rows = slots / Columns;
                Capacity = Columns * rows;
                Width = Align(Columns * tileWidth, 64);
                Height = Align(rows * tileHeight, 64);
                Bytes = Align(Width * Height * 4, TextureAllocationAlignment);
            }
        }

        private sealed class AtlasPage(AtlasPlan plan)
        {
            internal readonly AtlasPlan Plan = plan;
            internal nint Texture;
            internal ulong LastUse;
            private uint freeSlots = (1u << plan.Capacity) - 1;

            internal bool HasSpace => freeSlots != 0;
            internal int TileArea => Plan.TileWidth * Plan.TileHeight;
            internal bool Fits(Rectangle bounds) => bounds.Width <= Plan.TileWidth && bounds.Height <= Plan.TileHeight;
            internal Point Origin(int slot) => new(slot % Plan.Columns * Plan.TileWidth, slot / Plan.Columns * Plan.TileHeight);
            internal void ReturnSlot(int slot) => freeSlots |= 1u << slot;

            internal int TakeSlot()
            {
                int slot = BitOperations.TrailingZeroCount(freeSlots);
                freeSlots &= ~(1u << slot);
                return slot;
            }
        }

        private void ClearFrames()
        {
            frames.Clear();
            foreach (AtlasPage page in pages)
                Native12.CatDestroyPage(page.Texture);
            pages.Clear();
            CachedBytes = 0;
        }

        private void ReleaseResources()
        {
            ClearFrames();
            textureAllocationFailed = false;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            if (renderer is { } current)
            {
                lock (current)
                    ReleaseResources();
            }
        }

        private readonly record struct CacheFormat(int Width, int Height, float Scale, StyleKey Style);
        private readonly record struct FrameKey(float Phase, float Heading, float CropX, float CropY, bool Adaptive);
        private readonly record struct RunFrame(FrameKey Key, AtlasPage Page, int Slot, Rectangle Bounds, CachedPose Pose);

        private readonly struct CachedPose
        {
            internal readonly Prim[] Parts;
            internal readonly int Count;
            internal readonly V4 HeadCenter, HeadForward, HeadLeft, HeadUp;
            internal readonly float EyeOpen, Mouth;

            internal CachedPose(RigFrame frame, Prim[]? reusable)
            {
                Count = frame.prims.Count;
                Parts = reusable is not null && reusable.Length >= Count ? reusable : new Prim[Count];
                frame.prims.CopyTo(Parts);
                HeadCenter = frame.u.headC;
                HeadForward = frame.u.headF;
                HeadLeft = frame.u.headL;
                HeadUp = frame.u.headU;
                EyeOpen = frame.u.p1.w;
                Mouth = frame.u.p2.x;
            }
        }

        private readonly record struct StyleKey(Animal Animal, Pattern Pattern, Accessory Accessory, bool Nose,
            string Fur, string Fur2, string Eye, string Pupil, string Outline, string Inner, string Accent,
            float PupilSize, float EyeSize, float OutlineWidth, float Body, float Head, float Ears, float Tail, float Fluff)
        {
            internal StyleKey(Style style) : this(style.animal, style.pattern, style.accessory, style.nose,
                style.fur, style.fur2, style.eye, style.pupil, style.outline, style.inner, style.accessoryColor,
                style.pupilSize, style.eyeSize, style.outlineWidth, style.chub, style.head, style.ears, style.tail, style.fluff) { }
        }
    }
}
