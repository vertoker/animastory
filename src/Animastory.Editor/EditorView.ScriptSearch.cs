using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Search;

namespace Animastory;

public sealed partial class EditorView
{
    private readonly Button scriptSearch = WorkspaceToolbar.DockButton("Find in script", EditorIcons.Create(EditorIcon.Search));
    private readonly TextBox scriptQuery = new();
    private Border scriptSearchRow = null!;

    private Border BuildScriptSearchRow()
    {
        ConfigureSearchInput(scriptQuery, "Find in script");
        TextInputOptions.SetContentType(scriptQuery, TextInputContentType.Search);
        TextInputOptions.SetReturnKeyType(scriptQuery, TextInputReturnKeyType.Search);
        var replacement = new TextBox();
        ConfigureSearchInput(replacement, "Replace with");

        var result = EditorTheme.Label("", 11);
        result.TextTrimming = TextTrimming.CharacterEllipsis;
        result.VerticalAlignment = VerticalAlignment.Center;
        result.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBlock.TextProperty) ToolTip.SetTip(result, result.Text);
        };
        var message = new StackPanel { MaxWidth = compact ? 68 : 96, Margin = new Thickness(5, 0, 6, 0), Children = { result } };
        var feedback = new Border { Child = message, IsVisible = false };
        scriptQuery.InnerRightContent = feedback;

        var previous = SearchButton("Previous match", EditorIcon.Up, () => NavigateSearch(previous: true));
        var next = SearchButton("Next match", EditorIcon.Down, () => NavigateSearch(previous: false));
        var close = SearchButton("Close", EditorIcon.Close, () => CloseScriptSearch());
        var options = SearchButton("Search options", EditorIcon.Filter);
        options.IsVisible = !compact;
        var nextReplacement = SearchButton("Replace match", EditorIcon.Refresh, () => script.SearchPanel?.ReplaceNext());
        var allReplacements = SearchButton("Replace all matches", EditorIcon.Paste, () => script.SearchPanel?.ReplaceAll());
        var replaceRow = SearchRow(replacement, nextReplacement, allReplacements);
        replaceRow.IsVisible = false;
        scriptSearchRow = new Border
        {
            Name = "ScriptFindBar", IsVisible = false, Padding = new Thickness(5, 2), Background = EditorTheme.Surface,
            BorderBrush = EditorTheme.Frame, BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Spacing = 2, Children = { SearchRow(scriptQuery, previous, next, options, close), replaceRow } }
        };
        scriptSearch.Click += (_, _) => { if (!CloseScriptSearch()) OpenScriptSearch(replace: false); };
        scriptQuery.TextChanged += (_, _) =>
        {
            feedback.IsVisible = !string.IsNullOrEmpty(scriptQuery.Text);
            if (script.SearchPanel is { } panel) panel.SearchPattern = scriptQuery.Text ?? "";
        };
        replacement.TextChanged += (_, _) =>
        {
            if (script.SearchPanel is { } panel) panel.ReplacePattern = replacement.Text ?? "";
        };

        script.TemplateApplied += (_, _) =>
        {
            if (script.SearchPanel is not { } panel) return;
            // AvaloniaEdit still owns text matching and highlight rendering. The controls live in the toolbar row.
            panel.Width = panel.Height = 0;
            panel.IsHitTestVisible = false;
            panel.Template = new FuncControlTemplate<SearchPanel>((_, scope) =>
            {
                scope.Register("PART_searchTextBox", scriptQuery);
                scope.Register("PART_replaceTextBox", replacement);
                scope.Register("PART_MessageView", message);
                scope.Register("PART_MessageContent", result);
                return new Border();
            });
            panel.SearchOptionsChanged += (_, args) =>
            {
                // AvaloniaEdit initially counts from the last result even when it selects an earlier one.
                Dispatcher.UIThread.Post(() =>
                {
                    if (panel.IsOpened && panel.SearchPattern == args.SearchPattern && script.SelectionLength > 0)
                        panel.FindNext(script.SelectionStart);
                }, DispatcherPriority.Input);
            };
            replaceRow.Bind(IsVisibleProperty, panel.GetObservable(SearchPanel.IsReplaceModeProperty));
            options.Flyout = BuildFindOptions(panel);
        };
        script.PropertyChanged += (_, args) =>
        {
            if (args.Property == AvaloniaEdit.TextEditor.IsReadOnlyProperty && script.IsReadOnly &&
                script.SearchPanel is { } panel) panel.IsReplaceMode = false;
        };
        return scriptSearchRow;

        void ConfigureSearchInput(TextBox input, string name)
        {
            input.MinWidth = 0;
            input.MinHeight = compact ? 44 : 34;
            input.VerticalContentAlignment = VerticalAlignment.Center;
            EditorStrings.Bind(input, TextBox.PlaceholderTextProperty, name);
            EditorStrings.Bind(input, AutomationProperties.NameProperty, name);
        }

        Button SearchButton(string name, EditorIcon icon, Action? click = null)
        {
            var button = WorkspaceToolbar.DockButton(name, EditorIcons.Create(icon));
            button.MinWidth = button.MinHeight = compact ? 44 : 34;
            if (click is not null) button.Click += (_, _) => click();
            return button;
        }

        static Grid SearchRow(Control field, params Button[] buttons)
        {
            var row = new Grid { ColumnDefinitions = new("*"), ColumnSpacing = 2, Children = { field } };
            foreach (var button in buttons)
            {
                Grid.SetColumn(button, row.ColumnDefinitions.Count);
                row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                row.Children.Add(button);
            }
            return row;
        }
    }

    private MenuFlyout BuildFindOptions(SearchPanel panel)
    {
        var replace = ActionItem("Find and replace", () => panel.IsReplaceMode = !panel.IsReplaceMode);
        var matchCase = ActionItem("Match case", () => panel.MatchCase = !panel.MatchCase);
        var wholeWord = ActionItem("Whole words", () => panel.WholeWords = !panel.WholeWords);
        var regex = ActionItem("Regular expression", () => panel.UseRegex = !panel.UseRegex);
        foreach (var item in new[] { replace, matchCase, wholeWord, regex }) item.ToggleType = MenuItemToggleType.CheckBox;
        var menu = Menu(replace, matchCase, wholeWord, regex);
        menu.Opening += (_, _) =>
        {
            replace.IsEnabled = !script.IsReadOnly;
            replace.IsChecked = panel.IsReplaceMode;
            matchCase.IsChecked = panel.MatchCase;
            wholeWord.IsChecked = panel.WholeWords;
            regex.IsChecked = panel.UseRegex;
        };
        return menu;
    }

    private void OpenScriptSearch(bool replace)
    {
        if (!scriptSearch.IsEnabled || script.SearchPanel is not { } panel) return;
        CloseScriptExtraTools();
        scriptSearchRow.IsVisible = true;
        WorkspaceToolbar.SetActive(scriptSearch, true);
        panel.IsReplaceMode = replace;
        panel.Open();
        panel.ApplyTemplate();
        Dispatcher.UIThread.Post(() =>
        {
            if (!scriptSearchRow.IsVisible) return;
            scriptQuery.Focus();
            scriptQuery.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private bool CloseScriptSearch(bool restoreFocus = true)
    {
        if (!scriptSearchRow.IsVisible) return false;
        scriptSearchRow.IsVisible = false;
        WorkspaceToolbar.SetActive(scriptSearch, false);
        if (script.SearchPanel is { IsOpened: true } panel) panel.Close();
        if (compact && restoreFocus) scriptSearch.Focus();
        return true;
    }

    private void NavigateSearch(bool previous)
    {
        if (script.SearchPanel is not { IsOpened: true } panel) return;
        if (previous) panel.FindPrevious();
        else panel.FindNext();
        scriptQuery.Focus();
    }

    private void ScriptPanelKeys(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && CloseScriptExtraTools())
        {
            args.Handled = true;
        }
        else if (args.KeyModifiers == KeyModifiers.Control && args.PhysicalKey is PhysicalKey.F or PhysicalKey.H)
        {
            OpenScriptSearch(replace: args.PhysicalKey == PhysicalKey.H);
            args.Handled = true;
        }
        else if (scriptSearchRow.IsVisible &&
            (args.Key == Key.F3 || args.Key == Key.Enter && scriptQuery.IsFocused) &&
            args.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            NavigateSearch(previous: args.KeyModifiers == KeyModifiers.Shift);
            args.Handled = true;
        }
    }
}
