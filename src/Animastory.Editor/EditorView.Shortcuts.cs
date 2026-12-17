using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Animastory;

public sealed partial class EditorView
{
    public Action? DesktopFullScreenAction { get; set; }

    public bool DesktopTryFullScreen(KeyEventArgs args) =>
        settings.ShortcutMatches(AppCommand.FullScreen, args) && ToggleDesktopFullScreen();

    private bool ToggleDesktopFullScreen()
    {
        if (DesktopFullScreenAction is not { } toggle) return false;
        toggle();
        return true;
    }

    private void RegisterWorkspaceShortcuts()
    {
        timeline.ShortcutLabel = settings.Shortcut;
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (mediaPicker is not null || sourcePreview is not null || replacementPicker is not null || args.Source is not Control origin) return;
            var inScript = origin == script.TextArea || origin.GetVisualAncestors().Contains(script.TextArea);
            var otherTextInput = origin is TextBox || origin.FindAncestorOfType<TextBox>() is not null;
            if ((!otherTextInput || origin.GetVisualAncestors().Contains(timeline.Inspector)) && HistoryShortcut(AppSettings.Gesture(args)))
            {
                args.Handled = true;
                return;
            }
            if (inScript || otherTextInput)
            {
                if (settings.ShortcutMatches(AppCommand.SaveProject, args) && HasOpenProject)
                {
                    _ = SaveProjectFromShortcutAsync();
                    args.Handled = true;
                }
                return;
            }
            if (args.Key == Key.Space && args.KeyModifiers == KeyModifiers.None &&
                (origin is Button || origin.FindAncestorOfType<Button>() is not null)) return;
            args.Handled = TryRunWorkspaceShortcut(AppSettings.Gesture(args), allowScript: false,
                timelineFocused: IsTimelineSurface(origin));
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (args.Pointer.Type != PointerType.Mouse) return;
            var key = EditorShortcuts.MouseButton(args.GetCurrentPoint(this).Properties.PointerUpdateKind);
            if (key is not null)
                args.Handled = TryRunPointerShortcut(args, key);
        }, RoutingStrategies.Tunnel);
        if (!compact)
        {
            // TopLevel intercepts MouseBack before binding capture sees it. Handle navigation after
            // the editor and Settings have had a chance to use the physical button.
            AddHandler(PointerPressedEvent, (_, args) =>
            {
                if (args.Pointer.Type == PointerType.Mouse &&
                    args.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed)
                    OnBackRequested(this, args);
            }, RoutingStrategies.Bubble);
            AddHandler(KeyDownEvent, (_, args) =>
            {
                if (args.Key == Key.BrowserBack) OnBackRequested(this, args);
            }, RoutingStrategies.Bubble);
        }
        AddHandler(PointerWheelChangedEvent, (_, args) =>
        {
            if (args.Pointer.Type == PointerType.Mouse && args.Delta.Y != 0)
                args.Handled = TryRunPointerShortcut(args, args.Delta.Y > 0 ? "WheelUp" : "WheelDown");
        }, RoutingStrategies.Tunnel);
    }

    private bool TryRunPointerShortcut(PointerEventArgs args, string position) =>
        settingsScreen?.IsVisible == true ? settingsPointerCapture?.Invoke(args, position) == true :
        TryRunWorkspaceShortcut(AppSettings.Gesture(position, args.KeyModifiers), IsScriptSurface(args.Source),
            args.Source is Control control && IsTimelineSurface(control));

    private bool IsScriptSurface(object? source) =>
        source is Control control && (control == script || control.GetVisualAncestors().Contains(script));

    private static bool IsTimelineSurface(Control control) =>
        control is TimelineSurface or TimelineSurface.RulerInput ||
        control.GetVisualAncestors().Any(ancestor => ancestor is TimelineSurface or TimelineSurface.RulerInput);

    private bool TryRunWorkspaceShortcut(string gesture, bool allowScript, bool timelineFocused = false)
    {
        if (mediaPicker is not null || sourcePreview is not null || replacementPicker is not null || settingsScreen?.IsVisible == true ||
            switching || lifetime.IsCancellationRequested) return false;
        if (HistoryShortcut(gesture)) return true;
        if (timeline.GizmosVisible && !allowScript && workspaceRoot.IsVisible && gesture is "W" or "E" or "R")
        {
            timeline.SetGizmo(gesture == "W" ? TimelineEditor.GizmoMode.Move :
                gesture == "E" ? TimelineEditor.GizmoMode.Rotate : TimelineEditor.GizmoMode.Scale);
            return true;
        }
        if (timelineFocused && HasOpenProject && workspaceRoot.IsVisible)
        {
            if (settings.ShortcutMatches(AppCommand.Copy, gesture)) return timeline.CopySelectedClip();
            if (settings.ShortcutMatches(AppCommand.Paste, gesture)) return timeline.PasteSelectedClip();
        }
        foreach (var command in EditorShortcuts.Definitions.Keys)
        {
            if (command <= AppCommand.Source || !settings.ShortcutMatches(command, gesture)) continue;
            if (command is AppCommand.DuplicateClip or AppCommand.StepLeft or AppCommand.StepRight or AppCommand.TrackUp or AppCommand.TrackDown && !timelineFocused)
                return false;
            if (command is >= AppCommand.Play and <= AppCommand.AudioTrack)
                return HasOpenProject && workspaceRoot.IsVisible &&
                    (section == WorkspaceSection.Video || !compact && timelineFocused || section == WorkspaceSection.Media &&
                        command is AppCommand.Import or AppCommand.InsertAsset) &&
                    timeline.RunShortcut(command, fromMedia: section == WorkspaceSection.Media);
            switch (command)
            {
                case AppCommand.Projects: _ = DesktopShowProjectsAsync(); break;
                case AppCommand.OpenProject when !IsOpeningProject: _ = DesktopOpenFolderAsync(); break;
                case AppCommand.SaveProject when HasOpenProject: _ = SaveProjectFromShortcutAsync(); break;
                case AppCommand.SaveToFolder when HasOpenProject: _ = SaveToFolderAsync(); break;
                case AppCommand.RefreshProjects when projects.IsVisible: projects.Refresh(); break;
                case AppCommand.Settings: ShowSettings(); break;
                case AppCommand.FullScreen: return ToggleDesktopFullScreen();
                case AppCommand.Media when HasOpenProject: DesktopShowSection("Media"); break;
                case AppCommand.Script when HasOpenProject: DesktopShowSection("Script"); break;
                case AppCommand.Video when HasOpenProject: DesktopShowSection("Video"); break;
                case AppCommand.Inspector when workspaceRoot.IsVisible && toolbar.Inspector.IsEnabled &&
                    toolbar.Inspector.IsVisible: TogglePane(toolbar.Inspector, "Inspector", timeline.Inspector); break;
                case AppCommand.Session when workspaceRoot.IsVisible:
                    TogglePane(sessionPanel.Button, "Session", sessionPanel.Content); break;
                case AppCommand.Account when workspaceRoot.IsVisible: TogglePane(toolbar.Account, "Account", accountPanel); break;
                default: return false;
            }
            return true;
        }
        return allowScript && workspaceRoot.IsVisible && TryRunScriptShortcut(gesture);
    }
}
