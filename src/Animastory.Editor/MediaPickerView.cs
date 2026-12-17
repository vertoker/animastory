using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace Animastory;

internal enum DeviceMediaKind { Video, Audio, Images }

internal sealed record MediaImportFile(string Name, Func<CancellationToken, Task<Stream>> OpenRead);
internal sealed record DeviceMediaFile(string Id, MediaImportFile File, DeviceMediaKind Kind, string Folder);
internal sealed record DeviceMediaCatalog(IReadOnlyList<DeviceMediaFile> Files, bool CanRequestAccess, bool CanOpenSettings);

internal interface IDeviceMediaSource
{
    Task<DeviceMediaCatalog> LoadAsync(CancellationToken cancellation);
    Task RequestAccessAsync(CancellationToken cancellation);
    Task OpenAccessSettingsAsync(CancellationToken cancellation);
}

internal sealed class MediaPickerView : Grid, IDisposable
{
    private readonly IDeviceMediaSource source;
    private readonly CancellationTokenSource lifetime;
    private readonly TaskCompletionSource<IReadOnlyList<MediaImportFile>> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, DeviceMediaFile> selected = new(StringComparer.Ordinal);
    private IReadOnlyList<DeviceMediaFile> entries = [];
    private readonly TextBox search = new()
    {
        MinWidth = 0, MinHeight = 44, MaxLength = 128, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly ComboBox kind = new() { MinHeight = 44, MaxWidth = 140 };
    private readonly ListBox files = new() { SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle, Background = Brushes.Transparent };
    private readonly TextBlock status = EditorTheme.Label("");
    private readonly Button access = EditorStrings.Button("Allow media access", quiet: true);
    private readonly Button accessSettings = EditorStrings.Button("Settings", quiet: true);
    private readonly Button import = EditorStrings.Button("Import", primary: true);
    private bool rendering;
    private bool busy;

    public MediaPickerView(IDeviceMediaSource source, CancellationToken cancellation)
    {
        this.source = source;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Focusable = true;
        Background = EditorTheme.Canvas;
        RowDefinitions = new("Auto,Auto,*,Auto");

        EditorStrings.Bind(search, TextBox.PlaceholderTextProperty, "Search media");
        EditorStrings.Bind(search, AutomationProperties.NameProperty, "Search media");
        kind.ItemsSource = new[] { "All media", "Video", "Audio", "Images" }.Select(label =>
        {
            var option = new ComboBoxItem();
            EditorStrings.Bind(option, ContentControl.ContentProperty, label);
            return option;
        }).ToArray();
        kind.SelectedIndex = 0;
        search.TextChanged += (_, _) => Render();
        kind.SelectionChanged += (_, _) => Render();
        var filters = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { search, kind } };
        SetColumn(kind, 1);
        var cancel = EditorStrings.Button("Cancel", quiet: true);
        cancel.MinHeight = import.MinHeight = access.MinHeight = accessSettings.MinHeight = 44;
        cancel.HorizontalAlignment = import.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.Click += (_, _) => Cancel();
        import.Click += (_, _) => result.TrySetResult(selected.Values.Select(entry => entry.File).ToArray());
        access.Click += async (_, _) => await RefreshAsync(source.RequestAccessAsync);
        accessSettings.Click += async (_, _) => await RefreshAsync(source.OpenAccessSettingsAsync);
        access.IsVisible = accessSettings.IsVisible = false;
        import.IsEnabled = false;
        files.Classes.Add("assets");
        files.ItemTemplate = new FuncDataTemplate<DeviceMediaFile>((entry, _) => entry is null ? null : BuildRow(entry));
        files.SelectionChanged += (_, args) =>
        {
            if (rendering) return;
            foreach (var entry in args.RemovedItems.OfType<DeviceMediaFile>()) selected.Remove(entry.Id);
            foreach (var entry in args.AddedItems.OfType<DeviceMediaFile>()) selected[entry.Id] = entry;
            UpdateImport();
        };
        status.TextWrapping = TextWrapping.Wrap;
        status.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(new StackPanel
        {
            Spacing = 8, Margin = new Thickness(12, 12, 12, 0),
            Children = { EditorStrings.Title("Import media", 20), filters }
        });
        var permissionActions = new WrapPanel { Children = { access, accessSettings } };
        var notice = new StackPanel { Margin = new Thickness(12, 4), Spacing = 4, Children = { status, permissionActions } };
        SetRow(notice, 1);
        Children.Add(notice);
        files.Margin = new Thickness(10, 0);
        SetRow(files, 2);
        Children.Add(files);
        var actions = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Margin = new Thickness(12, 8, 12, 10),
            Children = { cancel, import } };
        SetColumn(import, 1);
        SetRow(actions, 3);
        Children.Add(actions);
    }

    public Task<IReadOnlyList<MediaImportFile>> ChooseAsync()
    {
        _ = RefreshAsync();
        return result.Task.WaitAsync(lifetime.Token);
    }

    public void Cancel() => result.TrySetResult([]);
    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }

    private async Task RefreshAsync(Func<CancellationToken, Task>? updateAccess = null)
    {
        if (busy) return;
        var cancellation = lifetime.Token;
        busy = true;
        access.IsEnabled = accessSettings.IsEnabled = false;
        UpdateImport();
        status.Text = EditorStrings.Get("Loading media…");
        try
        {
            if (updateAccess is not null) await updateAccess(cancellation);
            var catalog = await source.LoadAsync(cancellation);
            cancellation.ThrowIfCancellationRequested();
            entries = catalog.Files;
            var retained = entries.Where(entry => selected.ContainsKey(entry.Id)).ToArray();
            selected.Clear();
            foreach (var entry in retained) selected.Add(entry.Id, entry);
            access.IsVisible = catalog.CanRequestAccess;
            accessSettings.IsVisible = catalog.CanOpenSettings;
            Render();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            status.Text = error.Message;
            access.IsVisible = true;
        }
        finally
        {
            busy = false;
            access.IsEnabled = accessSettings.IsEnabled = true;
            UpdateImport();
        }
    }

    private void Render()
    {
        var compare = EditorStrings.Culture.CompareInfo;
        var query = (search.Text ?? "").Trim();
        var items = entries.Where(entry =>
            (kind.SelectedIndex <= 0 || (int)entry.Kind + 1 == kind.SelectedIndex) &&
            (compare.IndexOf(entry.File.Name, query, System.Globalization.CompareOptions.IgnoreCase) >= 0 ||
                compare.IndexOf(entry.Folder, query, System.Globalization.CompareOptions.IgnoreCase) >= 0)).ToArray();
        rendering = true;
        try
        {
            files.ItemsSource = items;
            foreach (var entry in items.Where(entry => selected.ContainsKey(entry.Id))) files.SelectedItems!.Add(entry);
        }
        finally { rendering = false; }
        status.Text = items.Length > 0 || entries.Count == 0 && (access.IsVisible || accessSettings.IsVisible)
            ? "" : EditorStrings.Get("No matching media");
    }

    private void UpdateImport()
    {
        import.Content = selected.Count == 0 ? EditorStrings.Get("Import") : EditorStrings.Format("Import ({0})", selected.Count);
        import.IsEnabled = !busy && selected.Count > 0;
    }

    private static Control BuildRow(DeviceMediaFile entry)
    {
        var icon = EditorIcons.Create(entry.Kind switch
        {
            DeviceMediaKind.Video => EditorIcon.Video,
            DeviceMediaKind.Audio => EditorIcon.Narrate,
            _ => EditorIcon.Media
        });
        icon.Foreground = EditorTheme.Muted;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var label = EditorTheme.Title(entry.File.Name, 13);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var folder = EditorTheme.Label(entry.Folder, 11);
        folder.TextTrimming = TextTrimming.CharacterEllipsis;
        folder.IsVisible = !string.IsNullOrEmpty(entry.Folder);
        var info = new StackPanel { Children = { label, folder }, Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center };
        var checkedItem = new CheckBox { IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        checkedItem.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(ListBoxItem.IsSelected))
        {
            Mode = BindingMode.OneWay,
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(ListBoxItem) }
        });
        var row = new Grid { MinHeight = 48, Margin = new Thickness(8, 0), ColumnDefinitions = new("28,*,28"),
            ColumnSpacing = 6, Children = { icon, info, checkedItem } };
        SetColumn(info, 1);
        SetColumn(checkedItem, 2);
        return row;
    }
}
