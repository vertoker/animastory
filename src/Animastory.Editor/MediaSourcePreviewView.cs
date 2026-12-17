using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Animastory;

internal sealed class MediaSourcePreviewView : Grid, IDisposable
{
    private readonly IMediaBackend backend;
    private readonly MediaAsset asset;
    private readonly string path;
    private readonly Grid stage = new() { Background = Brushes.Black, ClipToBounds = true };
    private readonly TextBlock failure = EditorTheme.Label("");
    private readonly TextBlock time = EditorTheme.Label("");
    private readonly Slider seek = new() { Minimum = 0, MinHeight = 44, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button play = EditorTheme.Button("", primary: true);
    private readonly Button close = EditorTheme.Button("", quiet: true);
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly CancellationTokenSource lifetime = new();
    private IMediaTransport? transport;
    private MediaPreview? image;
    private bool playing, updatingSeek, ended;
    private long lastSeek;
    private readonly bool compact;
    private Size playerSpace;

    public event Action? Closed;

    public MediaSourcePreviewView(IMediaBackend backend, MediaAsset asset, string path, bool compact)
    {
        this.backend = backend;
        this.asset = asset;
        this.path = path;
        this.compact = compact;
        Background = compact ? EditorTheme.Canvas : Brush.Parse("#B00A0A0A");

        SetIcon(close, EditorIcon.Close, "Close");
        close.Click += (_, _) => RequestClose();
        close.MinWidth = close.MinHeight = 44;
        var heading = EditorTheme.Title(asset.Name, 16);
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(heading, asset.Name);
        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { heading, close } };
        SetColumn(close, 1);

        var controls = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { play, seek, time } };
        SetColumn(seek, 1);
        SetColumn(time, 2);
        play.MinWidth = play.MinHeight = 44;
        play.Click += (_, _) => TogglePlayback();
        seek.Maximum = Math.Max(1, asset.DurationMs - 1);
        seek.SmallChange = 100;
        seek.LargeChange = 1000;
        EditorStrings.Bind(seek, AutomationProperties.NameProperty, "Source position");
        seek.ValueChanged += (_, _) =>
        {
            UpdateTime((long)seek.Value);
            if (updatingSeek) return;
            ended = false;
            lastSeek = Stopwatch.GetTimestamp();
            transport?.Seek((long)seek.Value);
        };
        controls.IsVisible = !asset.IsStill;
        UpdatePlaybackIcon();
        UpdateTime(0);
        clock.Tick += (_, _) =>
        {
            if (transport?.PlaybackPositionMs is long position &&
                (lastSeek == 0 || Stopwatch.GetElapsedTime(lastSeek) >= TimeSpan.FromMilliseconds(250)))
                ShowPosition(position);
        };

        failure.TextWrapping = TextWrapping.Wrap;
        failure.IsVisible = false;
        failure.Margin = new Thickness(12);
        failure.HorizontalAlignment = HorizontalAlignment.Center;
        failure.ZIndex = 1;
        stage.Children.Add(failure);
        if (asset.Kind == MediaKind.Audio)
        {
            stage.Background = EditorTheme.Canvas;
            var audio = EditorIcons.Create(EditorIcon.Narrate);
            audio.Width = audio.Height = 44;
            audio.Foreground = EditorTheme.Muted;
            audio.HorizontalAlignment = HorizontalAlignment.Center;
            audio.VerticalAlignment = VerticalAlignment.Center;
            stage.Children.Add(audio);
        }
        var player = new Grid { RowDefinitions = new(compact ? "Auto,Auto" : "*,Auto"), RowSpacing = 8, Children = { stage, controls } };
        SetRow(controls, 1);
        var content = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8, Children = { header } };
        var playerSlot = new Grid { Children = { player } };
        SetRow(playerSlot, 1);
        content.Children.Add(playerSlot);
        if (compact)
        {
            stage.Height = 180;
            player.VerticalAlignment = VerticalAlignment.Center;
            playerSlot.SizeChanged += (_, e) =>
            {
                playerSpace = e.NewSize;
                SizeStage();
            };
        }
        var card = EditorTheme.Card(content, new Thickness(12, 5, 12, 12), compact ? 0 : 8);
        if (!compact)
        {
            card.Margin = new Thickness(24);
            card.MaxWidth = 760;
            card.MaxHeight = asset.Kind == MediaKind.Audio ? 230 : 510;
            card.BorderBrush = EditorTheme.Frame;
            card.BorderThickness = new Thickness(1);
        }
        Children.Add(card);
    }

    public void RequestClose() => Closed?.Invoke();

    public void Show()
    {
        if (asset.IsStill)
        {
            close.Focus();
            _ = ShowImageAsync(lifetime.Token);
        }
        else
        {
            play.Focus();
            if (asset.Kind == MediaKind.Video) OpenTransport(0, startPlaying: false);
        }
    }

    private async Task ShowImageAsync(CancellationToken cancellation)
    {
        try
        {
            var decoded = await MediaImages.AnalyzeAsync(path, cancellation);
            if (cancellation.IsCancellationRequested) { decoded.Dispose(); return; }
            image = decoded;
            stage.Children.Add(new Image { Source = decoded.Frames[0], Stretch = Stretch.Uniform });
            SizeStage();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { ShowFailure(error.Message); }
    }

    private void OpenTransport(long position, bool startPlaying)
    {
        if (transport is null)
        {
            try { transport = backend.CreateTransport(asset.Kind == MediaKind.Video); }
            catch (Exception error) when (error is not OutOfMemoryException) { ShowFailure(error.Message); return; }
            if (transport.Surface is { } surface) stage.Children.Add(surface);
            if (compact && transport.Surface is VlcVideoSurface video) video.NewFrameRendered += SizeStage;
            transport.Failed += ShowFailure;
            transport.Ended += EndPlayback;
        }
        transport.Open(path, position, startPlaying);
    }

    private void SizeStage()
    {
        if (!compact || playerSpace.Width <= 0) return;
        var aspect = image?.Frames[0].Size.AspectRatio ?? (transport?.Surface as VlcVideoSurface)?.FrameAspectRatio ?? 16d / 9;
        var reservedControls = asset.IsStill ? 0 : 52;
        var preferred = asset.Kind == MediaKind.Audio ? 100 : playerSpace.Width / aspect;
        stage.Height = Math.Min(preferred, Math.Max(0, playerSpace.Height - reservedControls));
    }

    private void TogglePlayback()
    {
        if (playing) { Pause(); return; }
        var restart = ended;
        if (restart) ShowPosition(0);
        ended = false;
        lastSeek = 0;
        playing = true;
        UpdatePlaybackIcon();
        clock.Start();
        if (transport is null || restart) OpenTransport((long)seek.Value, startPlaying: true);
        else transport.SetPlaying(true);
    }

    public void Pause()
    {
        if (!playing) return;
        playing = false;
        clock.Stop();
        UpdatePlaybackIcon();
        transport?.SetPlaying(false);
    }

    private void EndPlayback()
    {
        if (!playing) return;
        ended = true;
        playing = false;
        clock.Stop();
        ShowPosition(asset.DurationMs);
        UpdatePlaybackIcon();
    }

    private void ShowPosition(long position)
    {
        updatingSeek = true;
        seek.Value = Math.Min(position, seek.Maximum);
        updatingSeek = false;
        UpdateTime(position);
    }

    private void UpdateTime(long position) =>
        time.Text = $"{TimelineSurface.FormatTime(position, false)} / {TimelineSurface.FormatTime(asset.DurationMs, false)}";

    private void UpdatePlaybackIcon() => SetIcon(play, playing ? EditorIcon.Pause : EditorIcon.Play, playing ? "Pause" : "Play");

    private static void SetIcon(Button button, EditorIcon icon, string label)
    {
        button.Content = EditorIcons.Create(icon);
        button.Padding = new Thickness(0);
        AutomationProperties.SetName(button, EditorStrings.Get(label));
        ToolTip.SetTip(button, EditorStrings.Get(label));
    }

    private void ShowFailure(string error)
    {
        if (lifetime.IsCancellationRequested) return;
        playing = false;
        clock.Stop();
        UpdatePlaybackIcon();
        play.IsEnabled = seek.IsEnabled = false;
        failure.Text = EditorStrings.Get(error);
        failure.IsVisible = true;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        clock.Stop();
        if (transport is { } current)
        {
            if (current.Surface is VlcVideoSurface video) video.NewFrameRendered -= SizeStage;
            current.Failed -= ShowFailure;
            current.Ended -= EndPlayback;
            current.Dispose();
        }
        image?.Dispose();
        lifetime.Dispose();
    }
}
