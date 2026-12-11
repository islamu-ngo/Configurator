namespace Configurator.Presentation;

internal readonly record struct WorkspaceCommandCatalog
{
    internal required WorkspaceNavigationProjection Navigation { get; init; }
    internal required string Locale { get; init; }
    internal required DefinitionSessionPrivacy Privacy { get; init; }
    internal required bool CanUndo { get; init; }
    internal required bool CanRedo { get; init; }

    internal IReadOnlyList<WorkspaceCommandDescriptor> Find(string? query)
    {
        WorkspaceCommandDescriptor[] commands =
        [
            new(WorkspaceCommandId.Undo, Title: Text("CommandUndoTitle"),
                Subtitle: Text("CommandUndoSubtitle"), ShortcutHint: "Ctrl+Z", IsEnabled: CanUndo),
            new(WorkspaceCommandId.Redo, Title: Text("CommandRedoTitle"),
                Subtitle: Text("CommandRedoSubtitle"), ShortcutHint: "Ctrl+Shift+Z", IsEnabled: CanRedo),
            new(WorkspaceCommandId.SwitchToSectionBySection, Title: Text("CommandSectionBySectionTitle"),
                Subtitle: Text("CommandSectionBySectionSubtitle"), ShortcutHint: "Alt+1", IsEnabled: true),
            new(WorkspaceCommandId.SwitchToAllSections, Title: Text("CommandAllSectionsTitle"),
                Subtitle: Text("CommandAllSectionsSubtitle"), ShortcutHint: "Alt+2", IsEnabled: true),
            new(WorkspaceCommandId.SwitchToReview, Title: Text("CommandReviewTitle"),
                Subtitle: Text("CommandReviewSubtitle"), ShortcutHint: "Alt+3", IsEnabled: true),
            new(WorkspaceCommandId.SwitchToFiles, Title: Text("CommandFilesTitle"),
                Subtitle: Text("CommandFilesSubtitle"), ShortcutHint: "Alt+4", IsEnabled: true),
            new(WorkspaceCommandId.ToggleNamingMode, Title: Text("CommandToggleNamingTitle"),
                Subtitle: Text("CommandToggleNamingSubtitle"), ShortcutHint: "Ctrl+Shift+K", IsEnabled: true),
            new(WorkspaceCommandId.ToggleInspector, Title: Text("CommandToggleInspectorTitle"),
                Subtitle: Text("CommandToggleInspectorSubtitle"), ShortcutHint: "F2", IsEnabled: true),
            new(WorkspaceCommandId.OpenDocumentEditor, Title: Text("CommandDocumentTitle"),
                Subtitle: Text("CommandDocumentSubtitle"), ShortcutHint: "Ctrl+Shift+E",
                IsEnabled: Privacy != DefinitionSessionPrivacy.BrowserNoSecrets),
            new(WorkspaceCommandId.OpenShortcutsHelp, Title: Text("CommandShortcutsTitle"),
                Subtitle: Text("CommandShortcutsSubtitle"), ShortcutHint: "?", IsEnabled: true),
            new(WorkspaceCommandId.JumpToNextError, Title: Text("CommandNextErrorTitle"),
                Subtitle: Text("CommandNextErrorSubtitle"), ShortcutHint: "F8",
                IsEnabled: Navigation.NextErrorSectionId is not null, TargetSectionId: Navigation.NextErrorSectionId),
            new(WorkspaceCommandId.JumpToNextRequired, Title: Text("CommandNextRequiredTitle"),
                Subtitle: Text("CommandNextRequiredSubtitle"), ShortcutHint: "F9",
                IsEnabled: Navigation.NextRequiredSectionId is not null, TargetSectionId: Navigation.NextRequiredSectionId),
            new(WorkspaceCommandId.JumpToNextUnvisited, Title: Text("CommandNextUnvisitedTitle"),
                Subtitle: Text("CommandNextUnvisitedSubtitle"), ShortcutHint: "F7",
                IsEnabled: Navigation.NextUnvisitedSectionId is not null, TargetSectionId: Navigation.NextUnvisitedSectionId)
        ];
        if (string.IsNullOrWhiteSpace(query)) return Array.AsReadOnly(commands);
        string needle = query.Trim();
        return Array.AsReadOnly(commands.Where(command =>
            command.Title.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            command.Subtitle.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            command.ShortcutHint.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToArray());
    }

    private string Text(string key) => PresentationStrings.Get(key, Locale);
}
