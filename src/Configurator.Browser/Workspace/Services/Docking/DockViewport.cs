namespace Configurator.Browser.Services.Docking;

internal readonly record struct ActivationGroupKey(DockScope Scope, DockSide? Side);

internal readonly record struct DockSideAllocationSlot(
    DockPanelId[] PanelIds,
    int Width,
    int Priority,
    int TieOrder);

/// <summary>Allocates available width across the shell and workspace without changing panel state.</summary>
internal sealed class DockViewport(Dictionary<DockPanelId, DockPanelEntry> entries)
{
    private readonly Dictionary<DockScope, int> _minimumContentWidths = [];
    private int _viewportWidth;
    private bool _isMobileViewport;

    /// <summary>Gets the most recently reported browser viewport width in CSS pixels, or 0 before measurement.</summary>
    public int ViewportWidth => _viewportWidth;

    public bool IsMobileViewport => _isMobileViewport;

    /// <summary>
    /// Returns true when <paramref name="scope"/> is deterministically forced into overlay presentation
    /// at the current viewport width (<c>&lt;= 760px</c> for all scopes; <c>&lt;= 1024px</c> for <see cref="DockScope.Shell"/>).
    /// </summary>
    public bool IsScopeForcedOverlay(DockScope scope)
    {
        if (_isMobileViewport || (_viewportWidth > 0 && _viewportWidth <= DockLayoutState.MobileOverlayBreakpointPx))
            return true;

        return scope == DockScope.Shell
            && _viewportWidth > 0
            && _viewportWidth <= DockLayoutState.ShellOverlayBreakpointPx;
    }

    public ActivationGroupKey GetActivationGroupKey(DockPanelEntry entry) =>
        _isMobileViewport
            ? new ActivationGroupKey(entry.Descriptor.Scope, null)
            : new ActivationGroupKey(entry.Descriptor.Scope, entry.Descriptor.Side);

    public bool ClearMinimumContentWidth(DockScope scope) => _minimumContentWidths.Remove(scope);

    public bool SetMinimumContentWidth(DockScope scope, int minimumContentWidth)
    {
        int normalizedMinimum = Math.Max(val1: 0, val2: minimumContentWidth);
        if (_minimumContentWidths.TryGetValue(scope, out int currentMinimum) && currentMinimum == normalizedMinimum)
            return false;

        _minimumContentWidths[scope] = normalizedMinimum;
        return true;
    }

    public bool Update(int viewportWidth, bool isMobile)
    {
        int normalizedWidth = Math.Max(val1: 0, val2: viewportWidth);
        bool effectiveMobile = isMobile || (normalizedWidth > 0 && normalizedWidth <= DockLayoutState.MobileOverlayBreakpointPx);
        bool changed = _viewportWidth != normalizedWidth || _isMobileViewport != effectiveMobile;
        _viewportWidth = normalizedWidth;
        _isMobileViewport = effectiveMobile;
        return changed;
    }

    public int GetEffectiveDockedWidth(DockScope scope, DockSide side)
    {
        if (IsScopeForcedOverlay(scope))
            return 0;

        HashSet<DockPanelId> overlayIds = ComputeOverlayPanelIds();
        DockPanelEntry[] docked = entries.Values
            .Where(entry => entry.Descriptor.Scope == scope
                && entry.Descriptor.Side == side
                && entry.State is { IsOpen: true, Mode: DockMode.Docked }
                && !overlayIds.Contains(entry.Descriptor.Id))
            .OrderBy(entry => entry.State.Order)
            .ToArray();

        if (docked.Length == 0)
            return 0;

        if (docked.Length > 1 && docked.All(entry => entry.Descriptor.StackStrategy == DockPanelStackStrategy.Split))
            return docked.Sum(entry => entry.State.Width);

        DockPanelEntry active = docked.FirstOrDefault(entry => entry.State.IsActive) ?? docked[0];
        return active.State.Width;
    }

    public bool ShouldRenderDockedPanelAsOverlay(DockPanelEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.State is not { IsOpen: true, Mode: DockMode.Docked })
            return false;

        if (IsScopeForcedOverlay(entry.Descriptor.Scope))
            return true;

        if (_viewportWidth <= 0)
            return false;

        DockPanelEntry? hypothetical = !entries.TryGetValue(entry.Descriptor.Id, out DockPanelEntry? stored)
            || stored != entry
            ? entry
            : null;

        return ComputeOverlayPanelIds(hypothetical).Contains(entry.Descriptor.Id);
    }

    public HashSet<DockPanelId> ComputeOverlayPanelIds(DockPanelEntry? hypotheticalEntry = null)
    {
        IEnumerable<DockPanelEntry> effectiveEntries = hypotheticalEntry is null
            ? entries.Values
            : entries.Values
                .Where(entry => entry.Descriptor.Id != hypotheticalEntry.Descriptor.Id)
                .Append(hypotheticalEntry);

        DockPanelEntry[] openDocked = effectiveEntries
            .Where(entry => entry.State is { IsOpen: true, Mode: DockMode.Docked })
            .ToArray();

        if (openDocked.Length == 0)
            return [];

        if (_isMobileViewport || (_viewportWidth > 0 && _viewportWidth <= DockLayoutState.MobileOverlayBreakpointPx))
            return openDocked.Select(entry => entry.Descriptor.Id).ToHashSet();

        if (_viewportWidth <= 0)
            return [];

        var overlayIds = new HashSet<DockPanelId>();
        var dockableEntries = new List<DockPanelEntry>(openDocked.Length);
        foreach (DockPanelEntry entry in openDocked)
        {
            if (IsScopeForcedOverlay(entry.Descriptor.Scope))
                overlayIds.Add(entry.Descriptor.Id);
            else
                dockableEntries.Add(entry);
        }

        if (dockableEntries.Count == 0)
            return overlayIds;

        AllocateSides(dockableEntries, overlayIds);
        return overlayIds;
    }

    private void AllocateSides(List<DockPanelEntry> dockableEntries, HashSet<DockPanelId> overlayIds)
    {
        int effectiveMinimumContentWidth = _minimumContentWidths.Count == 0
            ? DockLayoutState.DefaultMinimumContentWidth
            : _minimumContentWidths.Values.Max();

        int remainingContentWidth = _viewportWidth;

        foreach (DockSideAllocationSlot slot in CreateSlots(dockableEntries)
            .OrderByDescending(slot => slot.Priority)
            .ThenBy(slot => slot.TieOrder))
        {
            if (remainingContentWidth - slot.Width >= effectiveMinimumContentWidth)
            {
                remainingContentWidth -= slot.Width;
                continue;
            }

            foreach (DockPanelId id in slot.PanelIds)
                overlayIds.Add(id);
        }
    }

    private static List<DockSideAllocationSlot> CreateSlots(List<DockPanelEntry> dockableEntries)
    {
        var slots = new List<DockSideAllocationSlot>();
        foreach (IGrouping<(DockScope Scope, DockSide Side), DockPanelEntry> group in dockableEntries
            .Where(entry => entry.Descriptor.Side is DockSide.Start or DockSide.End)
            .GroupBy(entry => (entry.Descriptor.Scope, entry.Descriptor.Side)))
        {
            DockPanelEntry[] groupEntries = group.OrderBy(entry => entry.State.Order).ToArray();
            if (groupEntries.Length > 1
                && groupEntries.All(entry => entry.Descriptor.StackStrategy == DockPanelStackStrategy.Split))
            {
                foreach (DockPanelEntry entry in groupEntries)
                {
                    slots.Add(new DockSideAllocationSlot(
                        [entry.Descriptor.Id],
                        Width: entry.State.Width,
                        Priority: entry.Descriptor.ResponsivePriority,
                        TieOrder: entry.State.Order));
                }

                continue;
            }

            DockPanelEntry active = groupEntries.FirstOrDefault(entry => entry.State.IsActive) ?? groupEntries[0];
            slots.Add(new DockSideAllocationSlot(
                groupEntries.Select(entry => entry.Descriptor.Id).ToArray(),
                Width: active.State.Width,
                Priority: groupEntries.Max(entry => entry.Descriptor.ResponsivePriority),
                TieOrder: active.State.Order));
        }

        return slots;
    }
}
