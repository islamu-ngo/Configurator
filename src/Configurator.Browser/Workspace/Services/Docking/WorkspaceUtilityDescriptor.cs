namespace Configurator.Browser.Services.Docking;

using System.Collections.Immutable;
using Configurator.Browser.Resources;
using MudBlazor;

/// <summary>Canonical non-form utility panels hosted inside the single-active Workspace End Dock.</summary>
public enum WorkspaceUtilityKind
{
    Inspector,
    DocumentJson,
    Import,
    Profiles,
    TrustPrivacy
}

/// <summary>
/// Immutable metadata descriptor defining one Workspace End-Dock utility across docking,
/// the desktop utility rail, the narrow header Tools menu, and editor coordination.
/// </summary>
internal sealed record WorkspaceUtilityDescriptor
{
    public required WorkspaceUtilityKind Kind { get; init; }
    public required DockPanelId PanelId { get; init; }
    public required string ActionToken { get; init; }
    public required string TitleResourceKey { get; init; }
    public required string RailLabelResourceKey { get; init; }
    public required string AriaLabelResourceKey { get; init; }
    public required string Icon { get; init; }
    public required int Order { get; init; }
    public required int ResponsivePriority { get; init; }
    public required bool RequiresImportArtifacts { get; init; }

    public const int DefaultPanelWidth = 360;
    public const int MinimumPanelWidth = 300;
    public const int MaximumPanelWidth = 620;

    public string GetTitle(string locale) => BrowserStrings.Get(key: TitleResourceKey, locale: locale);

    public string GetRailLabel(string locale) => BrowserStrings.Get(key: RailLabelResourceKey, locale: locale);

    public string GetAriaLabel(string locale) => BrowserStrings.Get(key: AriaLabelResourceKey, locale: locale);

    public DockPanelDescriptor ToDockPanelDescriptor(string title, string ariaLabel) =>
        new DockPanelDescriptor(
            PanelId,
            DockScope.Workspace,
            DockSide.End,
            DockMode.Docked,
            Title: title,
            AriaLabel: ariaLabel,
            DefaultWidth: DefaultPanelWidth,
            MinWidth: MinimumPanelWidth,
            MaxWidth: MaximumPanelWidth,
            Order: Order,
            IsResizable: true,
            CanClose: true,
            PersistState: false,
            DockPanelStackStrategy.Tabbed,
            ResponsivePriority: ResponsivePriority,
            Icon: Icon,
            ShowHostHeader: true).Validate();

    public DockPanelDescriptor ToDockPanelDescriptor(string locale) =>
        ToDockPanelDescriptor(title: GetTitle(locale), ariaLabel: GetAriaLabel(locale));
}

/// <summary>Single canonical registry of all Browser workspace utilities.</summary>
internal static class WorkspaceUtilities
{
    public static WorkspaceUtilityDescriptor Inspector { get; } = new()
    {
        Kind = WorkspaceUtilityKind.Inspector,
        PanelId = new DockPanelId("workspace.inspector"),
        ActionToken = "inspector",
        TitleResourceKey = "DockTabInspector",
        RailLabelResourceKey = "RailLabelInspect",
        AriaLabelResourceKey = "InspectorPaneLabel",
        Icon = Icons.Material.Outlined.Info,
        Order = 10,
        ResponsivePriority = 20,
        RequiresImportArtifacts = false
    };

    public static WorkspaceUtilityDescriptor DocumentJson { get; } = new()
    {
        Kind = WorkspaceUtilityKind.DocumentJson,
        PanelId = new DockPanelId("workspace.document-json"),
        ActionToken = "document",
        TitleResourceKey = "DockTabDocumentJson",
        RailLabelResourceKey = "RailLabelJson",
        AriaLabelResourceKey = "DocumentJsonDockLabel",
        Icon = Icons.Material.Outlined.Code,
        Order = 20,
        ResponsivePriority = 30,
        RequiresImportArtifacts = false
    };

    public static WorkspaceUtilityDescriptor Import { get; } = new()
    {
        Kind = WorkspaceUtilityKind.Import,
        PanelId = new DockPanelId("workspace.import"),
        ActionToken = "import",
        TitleResourceKey = "UtilityImportTitle",
        RailLabelResourceKey = "RailLabelImport",
        AriaLabelResourceKey = "UtilityImportAriaLabel",
        Icon = Icons.Material.Outlined.UploadFile,
        Order = 30,
        ResponsivePriority = 20,
        RequiresImportArtifacts = true
    };

    public static WorkspaceUtilityDescriptor Profiles { get; } = new()
    {
        Kind = WorkspaceUtilityKind.Profiles,
        PanelId = new DockPanelId("workspace.profiles"),
        ActionToken = "profiles",
        TitleResourceKey = "UtilityProfilesTitle",
        RailLabelResourceKey = "RailLabelProfiles",
        AriaLabelResourceKey = "UtilityProfilesAriaLabel",
        Icon = Icons.Material.Outlined.Key,
        Order = 40,
        ResponsivePriority = 20,
        RequiresImportArtifacts = false
    };

    public static WorkspaceUtilityDescriptor TrustPrivacy { get; } = new()
    {
        Kind = WorkspaceUtilityKind.TrustPrivacy,
        PanelId = new DockPanelId("workspace.trust-privacy"),
        ActionToken = "trust-privacy",
        TitleResourceKey = "UtilityTrustPrivacyTitle",
        RailLabelResourceKey = "RailLabelPrivacy",
        AriaLabelResourceKey = "UtilityTrustPrivacyAriaLabel",
        Icon = Icons.Material.Outlined.Shield,
        Order = 50,
        ResponsivePriority = 20,
        RequiresImportArtifacts = false
    };

    public static ImmutableArray<WorkspaceUtilityDescriptor> All { get; } =
    [
        Inspector,
        DocumentJson,
        Import,
        Profiles,
        TrustPrivacy
    ];

    public static WorkspaceUtilityDescriptor Get(WorkspaceUtilityKind kind) => kind switch
    {
        WorkspaceUtilityKind.Inspector => Inspector,
        WorkspaceUtilityKind.DocumentJson => DocumentJson,
        WorkspaceUtilityKind.Import => Import,
        WorkspaceUtilityKind.Profiles => Profiles,
        WorkspaceUtilityKind.TrustPrivacy => TrustPrivacy,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static bool TryGetByPanelId(DockPanelId panelId, out WorkspaceUtilityDescriptor? descriptor)
    {
        ArgumentNullException.ThrowIfNull(panelId);
        foreach (WorkspaceUtilityDescriptor item in All)
        {
            if (item.PanelId == panelId)
            {
                descriptor = item;
                return true;
            }
        }

        descriptor = null;
        return false;
    }

    public static bool TryGetByActionToken(string? actionToken, out WorkspaceUtilityDescriptor? descriptor)
    {
        if (!string.IsNullOrWhiteSpace(actionToken))
        {
            foreach (WorkspaceUtilityDescriptor item in All)
            {
                if (string.Equals(a: item.ActionToken, b: actionToken, StringComparison.Ordinal))
                {
                    descriptor = item;
                    return true;
                }
            }
        }

        descriptor = null;
        return false;
    }
}
