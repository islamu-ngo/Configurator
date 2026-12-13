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
            Command(WorkspaceCommandId.Undo, title: "CommandUndoTitle", subtitle: "CommandUndoSubtitle",
                shortcut: "Ctrl+Z", CanUndo),
            Command(WorkspaceCommandId.Redo, title: "CommandRedoTitle", subtitle: "CommandRedoSubtitle",
                shortcut: "Ctrl+Shift+Z", CanRedo),
            Command(WorkspaceCommandId.SwitchToSectionBySection, title: "CommandSectionBySectionTitle", subtitle: "CommandSectionBySectionSubtitle",
                shortcut: "Alt+1"),
            Command(WorkspaceCommandId.SwitchToAllSections, title: "CommandAllSectionsTitle", subtitle: "CommandAllSectionsSubtitle",
                shortcut: "Alt+2"),
            Command(WorkspaceCommandId.SwitchToReview, title: "CommandReviewTitle", subtitle: "CommandReviewSubtitle",
                shortcut: "Alt+3"),
            Command(WorkspaceCommandId.SwitchToFiles, title: "CommandFilesTitle", subtitle: "CommandFilesSubtitle",
                shortcut: "Alt+4"),
            Command(WorkspaceCommandId.ToggleNamingMode, title: "CommandToggleNamingTitle", subtitle: "CommandToggleNamingSubtitle",
                shortcut: "Ctrl+Shift+K"),
            Command(WorkspaceCommandId.ToggleInspector, title: "CommandToggleInspectorTitle", subtitle: "CommandToggleInspectorSubtitle",
                shortcut: "F2"),
            Command(WorkspaceCommandId.OpenDocumentEditor, title: "CommandDocumentTitle", subtitle: "CommandDocumentSubtitle",
                shortcut: "Ctrl+Shift+E",
                Privacy != DefinitionSessionPrivacy.BrowserNoSecrets),
            Command(WorkspaceCommandId.OpenShortcutsHelp, title: "CommandShortcutsTitle", subtitle: "CommandShortcutsSubtitle",
                shortcut: "?"),
            Jump(WorkspaceCommandId.JumpToNextError, title: "CommandNextErrorTitle", subtitle: "CommandNextErrorSubtitle",
                shortcut: "F8", target: Navigation.NextErrorSectionId),
            Jump(WorkspaceCommandId.JumpToNextRequired, title: "CommandNextRequiredTitle", subtitle: "CommandNextRequiredSubtitle",
                shortcut: "F9", target: Navigation.NextRequiredSectionId),
            Jump(WorkspaceCommandId.JumpToNextUnvisited, title: "CommandNextUnvisitedTitle", subtitle: "CommandNextUnvisitedSubtitle",
                shortcut: "F7", target: Navigation.NextUnvisitedSectionId)
        ];
        if (string.IsNullOrWhiteSpace(query)) return Array.AsReadOnly(commands);
        string needle = query.Trim();
        return Array.AsReadOnly(commands.Where(command =>
            command.Title.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            command.Subtitle.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            command.ShortcutHint.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToArray());
    }

    private WorkspaceCommandDescriptor Jump(WorkspaceCommandId id, string title, string subtitle,
        string shortcut, string? target) =>
        Command(id, title: title, subtitle: subtitle, shortcut: shortcut, target is not null, target);

    private WorkspaceCommandDescriptor Command(WorkspaceCommandId id, string title, string subtitle,
        string shortcut, bool enabled = true, string? target = null) => new()
        {
            Id = id,
            Title = Text(title),
            Subtitle = Text(subtitle),
            ShortcutHint = shortcut,
            IsEnabled = enabled,
            TargetSectionId = target
        };

    private string Text(string key) => PresentationStrings.Get(key: key, locale: Locale);
}
