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
    private readonly List<GCHandle> decoderBuffers = [];
    private WriteableBitmap? bitmap;
    private double? displayAspect;
    public event Action? FramePresented;
    internal event Action? NewFrameRendered;
    private long frameVersion;
    private long renderedVersion;

    public void Attach(MediaPlayer player)
    {
        // The player is stopped before Clear releases buffers from every negotiated format.
        player.SetVideoFormatCallbacks(Configure, null);
        player.SetVideoCallbacks(Lock, null, Display);
    }

    private uint Configure(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height,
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
            var buffers = new FrameBuffers(this, new PixelSize((int)width, (int)height), (int)pitches, (int)lines);
            var handle = GCHandle.Alloc(buffers);
            lock (decoderBuffers) decoderBuffers.Add(handle);
            opaque = GCHandle.ToIntPtr(handle);
            Marshal.Copy(Chroma, 0, chroma, Chroma.Length);
            return 1;
        }
        catch (OutOfMemoryException) { return 0; }
    }

    private static IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        var frames = (FrameBuffers)GCHandle.FromIntPtr(opaque).Target!;
        Marshal.WriteIntPtr(planes, frames.Decoder);
        return IntPtr.Zero;
    }

    private static void Display(IntPtr opaque, IntPtr picture) =>
        ((FrameBuffers)GCHandle.FromIntPtr(opaque).Target!).Publish();

    private void Present(PixelSize size, int stride, byte[] pixels)
    {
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
        InvalidateVisual();
        frameVersion++;
        FramePresented?.Invoke();
    }

    public override void Render(DrawingContext context)
    {
        if (bitmap is not { } frame || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var size = frame.Size;
        var aspect = displayAspect is double sourceAspect
            ? (sourceAspect >= 1) == (size.Width >= size.Height) ? sourceAspect : 1 / sourceAspect
            : size.AspectRatio;
        var width = Math.Min(Bounds.Width, Bounds.Height * aspect);
        var height = width / aspect;
        context.DrawImage(frame, new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height));
        if (frameVersion != renderedVersion)
        {
            renderedVersion = frameVersion;
            NewFrameRendered?.Invoke();
        }
    }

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
        lock (decoderBuffers)
        {
            foreach (var handle in decoderBuffers)
            {
                ((FrameBuffers)handle.Target!).Dispose();
                handle.Free();
            }
            decoderBuffers.Clear();
        }
        bitmap?.Dispose();
        bitmap = null;
        displayAspect = null;
        InvalidateVisual();
    }

    // LibVLC owns the aligned decoder plane. A separate staging buffer keeps UI rendering off its callback thread.
    private sealed class FrameBuffers : IDisposable
    {
        private readonly VlcVideoSurface view;
        private readonly PixelSize size;
        private readonly int stride;
        private readonly object gate = new();
        private readonly byte[] pixels;
        private IntPtr allocation;
        private bool posted;

        public FrameBuffers(VlcVideoSurface view, PixelSize size, int stride, int allocationHeight)
        {
            this.view = view;
            this.size = size;
            this.stride = stride;
            pixels = new byte[stride * size.Height];
            allocation = Marshal.AllocHGlobal(stride * allocationHeight + 31);
            Decoder = (IntPtr)((allocation.ToInt64() + 31) & ~31L);
        }

        public IntPtr Decoder { get; }

        public void Publish()
        {
            lock (gate)
            {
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
                if (allocation != IntPtr.Zero) view.Present(size, stride, pixels);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                Marshal.FreeHGlobal(allocation);
                allocation = IntPtr.Zero;
            }
        }
    }
}
