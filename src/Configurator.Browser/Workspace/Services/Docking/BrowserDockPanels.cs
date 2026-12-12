namespace Configurator.Browser.Services.Docking;

/// <summary>Canonical Configurator dock descriptors aligned with ISLAMU Event rail and right-dock defaults.</summary>
internal static class BrowserDockPanels
{
    public static readonly DockPanelId StartNavId = new("shell.start-nav");
    public static readonly DockPanelId InspectorId = WorkspaceUtilities.Inspector.PanelId;
    public static readonly DockPanelId DocumentJsonId = WorkspaceUtilities.DocumentJson.PanelId;
    public static readonly DockPanelId ImportId = WorkspaceUtilities.Import.PanelId;
    public static readonly DockPanelId ProfilesId = WorkspaceUtilities.Profiles.PanelId;
    public static readonly DockPanelId TrustPrivacyId = WorkspaceUtilities.TrustPrivacy.PanelId;

    public static DockPanelDescriptor StartNav { get; } = new DockPanelDescriptor(
        StartNavId,
        DockScope.Shell,
        DockSide.Start,
        DockMode.Docked,
        Title: "Navigation",
        AriaLabel: "Application navigation",
        DefaultWidth: 256,
        MinWidth: 240,
        MaxWidth: 460,
        Order: 10,
        IsResizable: true,
        CanClose: true,
        PersistState: true,
        DockPanelStackStrategy.Tabbed,
        ResponsivePriority: 10).Validate();

    public static DockPanelDescriptor Inspector { get; } = CreateWorkspaceUtility(WorkspaceUtilityKind.Inspector, title: "Inspector (F2)", ariaLabel: "Field inspector");

    public static DockPanelDescriptor DocumentJson { get; } = CreateWorkspaceUtility(WorkspaceUtilityKind.DocumentJson, title: "Document (JSON)", ariaLabel: "Document JSON editor");

    public static DockPanelDescriptor Import { get; } = CreateWorkspaceUtility(WorkspaceUtilityKind.Import, title: "Import", ariaLabel: "Import existing configuration");

    public static DockPanelDescriptor Profiles { get; } = CreateWorkspaceUtility(WorkspaceUtilityKind.Profiles, title: "Profiles", ariaLabel: "Portable saved profiles");

    public static DockPanelDescriptor TrustPrivacy { get; } = CreateWorkspaceUtility(WorkspaceUtilityKind.TrustPrivacy, title: "Trust & Privacy", ariaLabel: "Workspace secret consent and privacy limits");

    public static DockPanelDescriptor CreateWorkspaceUtility(WorkspaceUtilityKind kind, string title, string ariaLabel) =>
        WorkspaceUtilities.Get(kind).ToDockPanelDescriptor(title: title, ariaLabel: ariaLabel);

    public static DockPanelDescriptor CreateWorkspaceUtility(WorkspaceUtilityKind kind, string locale) =>
        WorkspaceUtilities.Get(kind).ToDockPanelDescriptor(locale);

    public static DockPanelDescriptor CreateInspector(string title, string ariaLabel) =>
        CreateWorkspaceUtility(WorkspaceUtilityKind.Inspector, title: title, ariaLabel: ariaLabel);

    public static DockPanelDescriptor CreateDocumentJson(string title, string ariaLabel) =>
        CreateWorkspaceUtility(WorkspaceUtilityKind.DocumentJson, title: title, ariaLabel: ariaLabel);
}
