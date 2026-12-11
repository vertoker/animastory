using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using Bit.Bcrdt;

namespace AnimaStory;

public sealed class EditorView : UserControl
{
    private readonly TextBox address = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_URL") ?? "http://127.0.0.1:5087", PlaceholderText = "Server address", MinWidth = 210 };
    private readonly TextBox projectId = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_PROJECT") ?? "demo", PlaceholderText = "Project ID", MinWidth = 100 };
    private readonly TextBox token = new() { Text = Environment.GetEnvironmentVariable("ANIMASTORY_TOKEN"), PasswordChar = '●', PlaceholderText = "Access token", MinWidth = 140 };
    private readonly Button connect = new() { Content = "Connect" };
    private readonly TextBlock status = new() { Text = "Open a shared project", TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private readonly TextEditor script = new() { WordWrap = true, FontSize = 17, Padding = new Thickness(18), IsReadOnly = true };
    private readonly ComboBox mode = new() { ItemsSource = new[] { "Source", "Live Preview", "Reading" }, SelectedIndex = 1 };
    private readonly TextBox clipName = new() { PlaceholderText = "Clip name", MaxLength = 200 };
    private readonly Button attach = new() { Content = "Link selected text", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox clipList = new();
    private readonly ListBox editClips = new();
    private readonly TextBlock previewTitle = new() { Text = "Select a linked clip", FontSize = 20, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock previewQuote = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private TabControl? workspaceTabs;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MarkdownView markdown;
    private BcrdtTextInputBinding? binding;
    private ProjectConnection? connection;
    private IReadOnlyList<ClipLink> clips = [];
    private bool rendering;
    private Control? connectionForm;

    public EditorView(bool compact = false)
    {
        if (compact) address.Text = "https://animastory.vertoker.net";




        Background = new SolidColorBrush(Color.Parse("#131C19"));

        connect.Classes.Add("accent");
        attach.Classes.Add("accent");
        markdown = new MarkdownView(script.TextArea.TextView);
        var connectionBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,145,180,Auto"), ColumnSpacing = 8 };
        Place(connectionBar, address, 0);
        Place(connectionBar, projectId, 1);
        Place(connectionBar, token, 2);
        Place(connectionBar, connect, 3);

        if (compact) connectionBar.Children.Clear();
        connectionForm = compact
            ? new StackPanel { Spacing = 6, Children = { address, projectId, token, connect } }
            : connectionBar;
        Avalonia.Automation.AutomationProperties.SetName(script, "Script");

        var header = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(20, 16, 20, 14),
            Children =
            {
                new TextBlock { Text = "AnimaStory", FontSize = 24, FontWeight = FontWeight.SemiBold },
                connectionForm,
                status
            }
        };


        var editorPanel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        var toolbar = new DockPanel
        {
            Children =
            {
                new TextBlock { Text = "Script", FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                mode
            },
            LastChildFill = false
        };
        DockPanel.SetDock(mode, Dock.Right);
        editorPanel.Children.Add(toolbar);
        var scriptSurface = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1D2A24")),
            CornerRadius = new CornerRadius(8),
            Child = script
        };
        Grid.SetRow(scriptSurface, 1);
        editorPanel.Children.Add(scriptSurface);
        var linkBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Place(linkBar, clipName, 0);
        Place(linkBar, attach, 1);
        Grid.SetRow(linkBar, 2);
        editorPanel.Children.Add(linkBar);

        var preview = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1D2A24")),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18),
            Child = new StackPanel
            {
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { previewTitle, previewQuote }
            }
        };
        var media = Panel("Media", clipList);
        var linkedClips = Panel("Linked clips", editClips);
        Control body;
        if (compact)
        {
            var edit = new Grid { RowDefinitions = new RowDefinitions("3*,2*"), RowSpacing = 10 };
            edit.Children.Add(preview);
            Grid.SetRow(linkedClips, 1);
            edit.Children.Add(linkedClips);
            workspaceTabs = new TabControl
            {
                TabStripPlacement = Dock.Top,
                SelectedIndex = 0,
                ItemsSource = new[]
                {
                    new TabItem { Header = "Script", Content = editorPanel },
                    new TabItem { Header = "Media", Content = media },
                    new TabItem { Header = "Edit", Content = edit }
                }
            };
            body = workspaceTabs;
        }
        else
        {
            workspaceTabs = new TabControl
            {
                ItemsSource = new[]
                {
                    new TabItem { Header = "Script", Content = editorPanel },
                    new TabItem { Header = "Media", Content = media }
                }
            };
            var desktop = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("5*,4*"),
                RowDefinitions = new RowDefinitions("*,170"),
                ColumnSpacing = 14,
                RowSpacing = 12
            };
            Place(desktop, workspaceTabs, 0);
            Place(desktop, preview, 1);
            Grid.SetRow(linkedClips, 1);
            Grid.SetColumnSpan(linkedClips, 2);
            desktop.Children.Add(linkedClips);
            body = desktop;
        }
        body.Margin = new Thickness(20, 0, 20, 16);

        var root = new DockPanel { Children = { header, body } };
        DockPanel.SetDock(header, Dock.Top);
        Content = root;

        connect.Click += Connect;
        attach.Click += Attach;
        clipName.TextChanged += (_, _) => RefreshActions();
        clipList.SelectionChanged += JumpToClip;
        editClips.SelectionChanged += (_, _) => ShowPreview(editClips.SelectedIndex);
        mode.SelectionChanged += (_, _) => RefreshPreview();
        script.TextChanged += ScriptChanged;
        script.TextArea.SelectionChanged += (_, _) => TrackSelection();
        script.TextArea.Caret.PositionChanged += (_, _) =>
        {
            TrackSelection();
            var line = script.TextArea.Caret.Line;
            if (markdown.ActiveLine == line) return;
            markdown.ActiveLine = line;
            script.TextArea.TextView.Redraw();
        };
        DetachedFromVisualTree += OnClosed;
        RefreshPreview();
    }

    private static Control Panel(string title, ListBox list)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        grid.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold });
        Grid.SetRow(list, 1);
        grid.Children.Add(list);
        return grid;
    }

    private static ListBoxItem CreateClipItem(ClipLink clip) => new()
    {
        Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = clip.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = clip.Start is null ? "Text removed · " + clip.Quote : clip.Quote,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap
                }
            }
        }
    };

    private void ShowPreview(int index)
    {
        if (index < 0 || index >= clips.Count) return;
        previewTitle.Text = clips[index].Name;
        previewQuote.Text = clips[index].Quote;
    }

    private static void Place(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private async void Connect(object? sender, RoutedEventArgs args)
    {
        connect.IsEnabled = false;
        status.Text = "Connecting…";
        try
        {
            connection = await ProjectConnection.OpenAsync(address.Text ?? "", projectId.Text?.Trim() ?? "",
                token.Text ?? "", lifetime.Token,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnimaStory", "projects"));
            binding = new BcrdtTextInputBinding(connection.Shared.Text("script"), action => Dispatcher.UIThread.Post(action));
            binding.Changed += RefreshDocument;
            connection.Shared.Crdt.Updated += OnReplicaUpdated;
            if (connection.Shared.Sync is { } sync)
            {
                sync.StatusChanged += OnStatusChanged;
                sync.Synced += OnSynced;
            }
            rendering = true;
            script.Text = binding.Value;
            rendering = false;
            address.IsEnabled = projectId.IsEnabled = token.IsEnabled = false;
            if (connectionForm is not null) connectionForm.IsVisible = false;
            RefreshDocument();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            status.Text = exception.Message;
            connect.IsEnabled = true;
        }
    }

    private void OnReplicaUpdated(BcrdtUpdateEventArgs _) => Dispatcher.UIThread.Post(RefreshDocument);
    private void OnStatusChanged(BcrdtConnectionStatus _) => Dispatcher.UIThread.Post(RefreshStatus);
    private void OnSynced() => Dispatcher.UIThread.Post(RefreshStatus);

    private void RefreshDocument()
    {
        if (connection is null || binding is null) return;
        rendering = true;
        try
        {
            if (binding.HasPendingChanges)
            {
                var update = binding.CreateUpdate();
                if (script.Text == update.Expected)
                {
                    if (script.Text != update.Value)
                    {
                        script.Document.Replace(0, script.Document.TextLength, update.Value);
                        // Remote edits must not be replayed as local undo commands.
                        script.Document.UndoStack.ClearAll();
                    }
                    script.Select(update.SelectionStart, update.SelectionEnd - update.SelectionStart);
                    binding.Acknowledge(update);
                }
                else
                {
                    binding.Reject(update);
                }
            }

            var current = connection.Project.Clips();
            if (!clips.SequenceEqual(current))
            {
                clips = current;
                clipList.ItemsSource = clips.Select(CreateClipItem).ToArray();
                editClips.ItemsSource = clips.Select(CreateClipItem).ToArray();
            }
            RefreshPreview();
            RefreshStatus();
        }
        finally
        {
            rendering = false;
        }
    }

    private void RefreshStatus()
    {
        if (connection is null) return;
        status.Text = connection.Shared.IsSynced
            ? "Synced · " + connection.Shared.Id
            : "Connection: " + connection.Shared.ConnectionStatus;
        RefreshActions();
    }

    private void ScriptChanged(object? sender, EventArgs args)
    {
        if (rendering || binding is null) return;
        binding.ApplyInput(script.Text, script.SelectionStart, script.SelectionStart + script.SelectionLength);
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        markdown.Reading = mode.SelectedIndex == 2;
        markdown.Preview = mode.SelectedIndex != 0;
        script.IsReadOnly = binding is null || markdown.Reading;
        markdown.Update(script.Text, clips);
        RefreshActions();
    }

    private void TrackSelection()
    {
        if (!rendering && binding is not null)
            binding.SetSelection(script.SelectionStart, script.SelectionStart + script.SelectionLength);
        RefreshActions();
    }

    private void RefreshActions() => attach.IsEnabled =
        connection?.Shared.IsSynced == true && !markdown.Reading && script.SelectionLength > 0 &&
        !string.IsNullOrWhiteSpace(clipName.Text);

    private void Attach(object? sender, RoutedEventArgs args)
    {
        if (connection is null || binding is null || script.SelectionLength == 0) return;
        var start = binding.ToDocumentIndex(script.SelectionStart);
        var end = binding.ToDocumentIndex(script.SelectionStart + script.SelectionLength);
        if (end <= start) return;
        connection.Project.Attach(start, end - start, clipName.Text ?? "");
        clipName.Clear();
        RefreshDocument();
    }

    private void JumpToClip(object? sender, SelectionChangedEventArgs args)
    {
        ShowPreview(clipList.SelectedIndex);
        if (clipList.SelectedIndex < 0 || clipList.SelectedIndex >= clips.Count ||
            clips[clipList.SelectedIndex].Start is not int start) return;
        if (workspaceTabs is not null) workspaceTabs.SelectedIndex = 0;
        var clip = clips[clipList.SelectedIndex];
        if (start + clip.Length > script.Document.TextLength) return;
        script.Focus();
        script.Select(start, clip.Length);
        script.ScrollToLine(script.Document.GetLineByOffset(start).LineNumber);
    }

    private async void OnClosed(object? sender, EventArgs args) => await CloseProjectAsync();

    public async Task CloseProjectAsync()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        binding?.Dispose();
        if (connection is not null)
        {
            connection.Shared.Crdt.Updated -= OnReplicaUpdated;
            if (connection.Shared.Sync is { } sync)
            {
                sync.StatusChanged -= OnStatusChanged;
                sync.Synced -= OnSynced;
            }
            await connection.DisposeAsync();
            connection = null;
        }
        lifetime.Dispose();
    }
}
