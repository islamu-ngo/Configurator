namespace Configurator.Browser.Services.Docking;

/// <summary>Restores only registered, persisted panels and normalizes selection within each activation group.</summary>
internal sealed class DockLayoutSnapshots(Dictionary<DockPanelId, DockPanelEntry> entries, DockViewport viewport)
{
    public DockLayoutSnapshot CreateSnapshot(string layoutKey, DockScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layoutKey);

        DockPanelState[] panels = entries.Values
            .Where(entry => entry.Descriptor.Scope == scope && entry.Descriptor.PersistState)
            .OrderBy(entry => entry.Descriptor.Scope)
            .ThenBy(entry => entry.Descriptor.Side)
            .ThenBy(entry => entry.State.Order)
            .Select(entry => entry.State)
            .ToArray();

        return new DockLayoutSnapshot(layoutKey, panels, DateTimeOffset.UtcNow);
    }

    public bool RestoreSnapshot(DockLayoutSnapshot snapshot, string layoutKey, DockScope scope)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(layoutKey);

        if (!string.Equals(a: snapshot.LayoutKey, b: layoutKey, StringComparison.Ordinal))
            return false;

        bool restoredAny = false;
        Dictionary<DockPanelId, DockPanelState> nextStates = entries.ToDictionary(entry => entry.Key, entry => entry.Value.State);

        foreach (DockPanelState panelState in snapshot.Panels)
        {
            if (!entries.TryGetValue(panelState.Id, out DockPanelEntry? entry)
                || entry.Descriptor.Scope != scope
                || !entry.Descriptor.PersistState)
            {
                continue;
            }

            nextStates[panelState.Id] = RestorePanel(entry.Descriptor, currentState: nextStates[panelState.Id], panelState: panelState);
            restoredAny = true;
        }

        if (!restoredAny)
            return false;

        NormalizeActiveStates(nextStates);

        bool changed = false;

        foreach (DockPanelEntry entry in entries.Values.ToArray())
        {
            DockPanelState nextState = nextStates[entry.Descriptor.Id];
            if (entry.State == nextState)
                continue;

            entries[entry.Descriptor.Id] = entry with { State = nextState };
            changed = true;
        }

        return changed;
    }

    private static DockPanelState RestorePanel(DockPanelDescriptor descriptor, DockPanelState currentState, DockPanelState panelState)
    {
        int width = descriptor.IsResizable
            ? Math.Clamp(value: panelState.Width, min: descriptor.MinWidth, max: descriptor.MaxWidth)
            : currentState.Width;
        bool isOpen = panelState.IsOpen || (!descriptor.CanClose && currentState.IsOpen);

        return panelState with
        {
            IsOpen = isOpen,
            Width = width,
            IsActive = isOpen && panelState.IsActive
        };
    }

    private void NormalizeActiveStates(Dictionary<DockPanelId, DockPanelState> nextStates)
    {
        foreach (DockPanelId id in nextStates.Keys.ToArray())
        {
            DockPanelState state = nextStates[id];
            if (state is { IsOpen: false, IsActive: true })
                nextStates[id] = state with { IsActive = false };
        }

        foreach (IGrouping<ActivationGroupKey, DockPanelEntry> group in entries.Values.GroupBy(viewport.GetActivationGroupKey))
        {
            DockPanelEntry[] openEntries = group
                .Where(entry => nextStates[entry.Descriptor.Id].IsOpen)
                .OrderBy(entry => nextStates[entry.Descriptor.Id].Order)
                .ThenBy(entry => entry.Descriptor.Title, StringComparer.Ordinal)
                .ToArray();

            DockPanelEntry[] activeEntries = openEntries
                .Where(entry => nextStates[entry.Descriptor.Id].IsActive)
                .ToArray();

            if (activeEntries.Length == 0 && openEntries.Length > 0)
            {
                DockPanelEntry firstOpenEntry = openEntries[0];
                DockPanelState state = nextStates[firstOpenEntry.Descriptor.Id];
                nextStates[firstOpenEntry.Descriptor.Id] = state with { IsActive = true };
                continue;
            }

            foreach (DockPanelEntry entry in activeEntries.Skip(1))
            {
                DockPanelState state = nextStates[entry.Descriptor.Id];
                nextStates[entry.Descriptor.Id] = state with { IsActive = false };
            }
        }
    }
}
