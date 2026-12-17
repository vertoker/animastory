using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace Animastory;

internal sealed class VlcVideoSurface(int maxDimension) : Control
{
    private static readonly byte[] Chroma = "RV32"u8.ToArray();
    private static readonly FramePixelPool PixelPool = new(12, 32 * 1024 * 1024);
    private volatile FrameScope? currentScope;
    private WriteableBitmap? bitmap;
    private Bitmap? exactStill;
    private Bitmap? stagedStill;
    private bool coordinated;
    private bool pendingClear;
    private bool freezeFrames;
    private bool releaseStillOnFrame;
    private double? displayAspect;
    public event Action? FramePresented;
    internal bool PendingSeek => freezeFrames && waiting;
    private bool waiting;
    internal event Action? SeekCompleted;
    internal Size FrameSize => (exactStill ?? (Bitmap?)bitmap)?.Size ?? default;
    internal double? FrameAspectRatio => FrameSize is { Width: > 0, Height: > 0 } size ? AspectRatio(size) : null;
    internal event Action? NewFrameRendered;
    private long frameVersion;
    private long renderedVersion;

    public FrameScope Attach(MediaPlayer player)
    {
        var scope = new FrameScope(this, maxDimension);
        currentScope = scope;
        player.SetVideoFormatCallbacks(scope.Configure, null);
        player.SetVideoCallbacks(Lock, null, Display);
        return scope;
    }

    private static IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        var frames = (FrameBuffers)GCHandle.FromIntPtr(opaque).Target!;
        Marshal.WriteIntPtr(planes, frames.Decoder);
        return IntPtr.Zero;
    }

    private static void Display(IntPtr opaque, IntPtr picture) =>
        ((FrameBuffers)GCHandle.FromIntPtr(opaque).Target!).Publish();

    internal sealed class FrameScope(VlcVideoSurface view, int maxDimension) : IDisposable
    {
        private readonly List<GCHandle> buffers = [];
        private volatile bool retired;

        public uint Configure(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height,
            ref uint pitches, ref uint lines)
        {
            if (width == 0 || height == 0) return 0;
            var scale = Math.Min(1, (double)maxDimension / Math.Max(width, height));
            width = (uint)Math.Max(1, Math.Round(width * scale));
            height = (uint)Math.Max(1, Math.Round(height * scale));
            pitches = (width * 4 + 31) & ~31u;
            lines = (height + 31) & ~31u;
            try
            {
                var frames = new FrameBuffers(this, view, new PixelSize((int)width, (int)height), (int)pitches, (int)lines);
                var handle = GCHandle.Alloc(frames);
                lock (buffers) buffers.Add(handle);
                opaque = GCHandle.ToIntPtr(handle);
                Marshal.Copy(Chroma, 0, chroma, Chroma.Length);
                return 1;
            }
            catch (OutOfMemoryException) { return 0; }
        }

        public bool IsCurrent => !retired && view.currentScope == this;
        public void Retire() => retired = true;
        public void Dispose()
        {
            lock (buffers)
            {
                foreach (var handle in buffers)
                {
                    ((FrameBuffers)handle.Target!).Dispose();
                    handle.Free();
                }
                buffers.Clear();
            }
        }
    }

    private void Present(PixelSize size, int stride, byte[] pixels)
    {
        if (freezeFrames) return;
        if (bitmap?.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }
        using (var destination = bitmap.Lock())
        {
            var rowSize = size.Width * 4;
            if (stride == rowSize && destination.RowBytes == rowSize)
                Marshal.Copy(pixels, 0, destination.Address, rowSize * size.Height);
            else
                for (var y = 0; y < size.Height; y++)
                    Marshal.Copy(pixels, y * stride, IntPtr.Add(destination.Address, y * destination.RowBytes), rowSize);
        }
        if (releaseStillOnFrame)
        {
            releaseStillOnFrame = false;
            ClearStill();
        }
        InvalidateVisual();
        frameVersion++;
        FramePresented?.Invoke();
    }

    public override void Render(DrawingContext context)
    {
        if ((exactStill ?? (Bitmap?)bitmap) is not { } frame || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var aspect = AspectRatio(frame.Size);
        var width = Math.Min(Bounds.Width, Bounds.Height * aspect);
        var height = width / aspect;
        context.DrawImage(frame, new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height));
        if (frameVersion != renderedVersion)
        {
            renderedVersion = frameVersion;
            NewFrameRendered?.Invoke();
        }
    }

    private double AspectRatio(Size size) => displayAspect is double sourceAspect
        ? (sourceAspect >= 1) == (size.Width >= size.Height) ? sourceAspect : 1 / sourceAspect
        : size.AspectRatio;

    public void ReadAspect(MediaPlayer player)
    {
        using var media = player.Media;
        if (media is null) return;
        foreach (var track in media.Tracks)
        {
            if (track.TrackType != TrackType.Video) continue;
            var video = track.Data.Video;
            if (video.Width == 0 || video.Height == 0) continue;
            var sar = video.SarNum != 0 && video.SarDen != 0 ? (double)video.SarNum / video.SarDen : 1;
            displayAspect = (double)video.Width / video.Height * sar;
            InvalidateVisual();
            break;
        }
    }

    public void Clear()
    {
        waiting = false;
        freezeFrames = false;
        releaseStillOnFrame = false;
        if (coordinated)
        {
            stagedStill?.Dispose();
            stagedStill = null;
            pendingClear = true;
        }
        else ClearStill();
        currentScope?.Retire();
        currentScope = null;
        if (!coordinated)
        {
            bitmap?.Dispose();
            bitmap = null;
            displayAspect = null;
        }
        InvalidateVisual();
    }

    internal void CoordinateStillFrames() => coordinated = true;
    internal void FreezeFrames()
    {
        stagedStill?.Dispose();
        stagedStill = null;
        pendingClear = false;
        waiting = true;
        freezeFrames = true;
        releaseStillOnFrame = false;
    }
    internal void ResumeFrames()
    {
        stagedStill?.Dispose();
        stagedStill = null;
        waiting = false;
        pendingClear = false;
        freezeFrames = false;
        releaseStillOnFrame = true;
    }

    internal void PublishStill()
    {
        if (!pendingClear && stagedStill is null) return;
        if (pendingClear)
        {
            pendingClear = false;
            exactStill?.Dispose();
            exactStill = null;
            bitmap?.Dispose();
            bitmap = null;
            displayAspect = null;
        }
        if (stagedStill is not null)
        {
            exactStill?.Dispose();
            exactStill = stagedStill;
            stagedStill = null;
        }
        InvalidateVisual();
    }

    internal void DisposeFrames()
    {
        coordinated = false;
        stagedStill?.Dispose();
        stagedStill = null;
        Clear();
    }

    internal void SetStill(Bitmap frame, bool current = true)
    {
        if (coordinated && freezeFrames)
        {
            if (!current) { frame.Dispose(); return; }
            stagedStill?.Dispose();
            stagedStill = frame;
            FinishSeek();
            return;
        }
        exactStill?.Dispose();
        exactStill = frame;
        if (current) FinishSeek();
        InvalidateVisual();
    }

    internal void FinishSeek(bool force = false)
    {
        if (!waiting && !force) return;
        waiting = false;
        SeekCompleted?.Invoke();
    }

    internal void ClearStill()
    {
        if (coordinated && freezeFrames) return;
        exactStill?.Dispose();
        exactStill = null;
        InvalidateVisual();
    }

    // LibVLC owns the aligned decoder plane. A separate staging buffer keeps UI rendering off its callback thread.
    private sealed class FrameBuffers : IDisposable
    {
        private readonly FrameScope scope;
        private readonly VlcVideoSurface view;
        private readonly PixelSize size;
        private readonly int stride;
        private readonly object gate = new();
        private readonly byte[] pixels;
        private IntPtr allocation;
        private bool posted;

        public FrameBuffers(FrameScope scope, VlcVideoSurface view, PixelSize size, int stride, int allocationHeight)
        {
            this.scope = scope;
            this.view = view;
            this.size = size;
            this.stride = stride;
            pixels = PixelPool.Rent(checked(stride * size.Height));
            try { allocation = Marshal.AllocHGlobal(checked(stride * allocationHeight + 31)); }
            catch { PixelPool.Return(pixels); throw; }
            Decoder = (IntPtr)((allocation.ToInt64() + 31) & ~31L);
        }

        public IntPtr Decoder { get; }

        public void Publish()
        {
            lock (gate)
            {
                if (!scope.IsCurrent) return;
                Marshal.Copy(Decoder, pixels, 0, pixels.Length);
                if (posted) return;
                posted = true;
            }
            Dispatcher.UIThread.Post(Present, DispatcherPriority.Render);
        }

        private void Present()
        {
            lock (gate)
            {
                posted = false;
                if (allocation != IntPtr.Zero && scope.IsCurrent) view.Present(size, stride, pixels);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (allocation == IntPtr.Zero) return;
                Marshal.FreeHGlobal(allocation);
                allocation = IntPtr.Zero;
                PixelPool.Return(pixels);
            }
        }
    }
}
