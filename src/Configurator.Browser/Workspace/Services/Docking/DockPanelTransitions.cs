namespace Configurator.Browser.Services.Docking;

/// <summary>Applies user actions and tracks which responsive overlays the user explicitly activated.</summary>
internal sealed class DockPanelTransitions(
    Dictionary<DockPanelId, DockPanelEntry> entries,
    DockViewport viewport,
    Action<DockLayoutChangeReason> notifyChanged)
{
    private readonly HashSet<DockPanelId> _userActivatedInOverlay = [];

    public void Forget(DockPanelId id) => _userActivatedInOverlay.Remove(id);

    public void Open(DockPanelId id, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction)
    {
        ArgumentNullException.ThrowIfNull(id);
        DockPanelEntry activeEntry = RequireEntry(id);
        bool changed = false;

        if (reason is DockLayoutChangeReason.UserAction)
        {
            foreach (DockPanelEntry entry in entries.Values)
            {
                if (IsActivationGroupEntry(entry: entry, activeEntry: activeEntry))
                    _userActivatedInOverlay.Remove(entry.Descriptor.Id);
            }

            if (viewport.ShouldRenderDockedPanelAsOverlay(activeEntry with
            {
                State = activeEntry.State with { IsOpen = true, IsActive = true }
            }))
            {
                _userActivatedInOverlay.Add(id);
            }
        }

        foreach (DockPanelEntry entry in entries.Values.ToArray())
        {
            if (!IsActivationGroupEntry(entry: entry, activeEntry: activeEntry))
                continue;

            bool shouldItemBeOpen = entry.Descriptor.Id == id || entry.State.IsOpen;
            bool shouldItemBeActive = entry.Descriptor.Id == id;
            DockPanelState nextState = entry.State with
            {
                IsOpen = shouldItemBeOpen,
                IsActive = shouldItemBeActive
            };

            if (entry.State != nextState)
            {
                SetEntryState(entry.Descriptor.Id, nextState);
                changed = true;
            }
        }

        SanitizeOverlayActiveStates();

        if (changed)
            notifyChanged(reason);
    }

    /// <summary>
    /// Atomically closes sibling closable panels in the same <c>(Scope, Side)</c> group while opening
    /// and activating <paramref name="id"/> in a single state transition and change notification.
    /// </summary>
    public void OpenExclusive(DockPanelId id, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction)
    {
        ArgumentNullException.ThrowIfNull(id);
        DockPanelEntry target = RequireEntry(id);

        if (reason is DockLayoutChangeReason.UserAction)
        {
            foreach (DockPanelEntry entry in entries.Values)
            {
                if (IsSameSideGroup(entry: entry, target: target) || IsActivationGroupEntry(entry: entry, activeEntry: target))
                    _userActivatedInOverlay.Remove(entry.Descriptor.Id);
            }
        }

        bool changed = ApplyExclusiveSelection(target);

        if (reason is DockLayoutChangeReason.UserAction)
        {
            DockPanelEntry updatedTarget = RequireEntry(id);
            if (viewport.ShouldRenderDockedPanelAsOverlay(updatedTarget))
                _userActivatedInOverlay.Add(id);
        }

        SanitizeOverlayActiveStates();

        if (changed)
            notifyChanged(reason);
    }

    private bool ApplyExclusiveSelection(DockPanelEntry target)
    {
        bool changed = false;
        foreach (DockPanelEntry entry in entries.Values.ToArray())
        {
            if (!IsSameSideGroup(entry: entry, target: target))
            {
                if (IsActivationGroupEntry(entry: entry, activeEntry: target) && entry.State.IsActive)
                {
                    SetEntryState(entry.Descriptor.Id, entry.State with { IsActive = false });
                    changed = true;
                }

                continue;
            }

            bool isTarget = entry.Descriptor.Id == target.Descriptor.Id;
            if (!isTarget && !entry.Descriptor.CanClose)
                continue;

            DockPanelState nextState = isTarget
                ? entry.State with { IsOpen = true, IsActive = true }
                : entry.State with { IsOpen = false, IsActive = false };

            if (entry.State != nextState)
            {
                SetEntryState(entry.Descriptor.Id, nextState);
                changed = true;
            }
        }

        return changed;
    }

    public void SanitizeOverlayActiveStates()
    {
        HashSet<DockPanelId> overlayIds = viewport.ComputeOverlayPanelIds();
        foreach (DockPanelEntry entry in entries.Values.ToArray())
        {
            if (entry.State.Mode != DockMode.Docked)
                continue;

            bool isOverlay = entry.State.IsOpen && overlayIds.Contains(entry.Descriptor.Id);
            if (!isOverlay)
                _userActivatedInOverlay.Remove(entry.Descriptor.Id);

            bool expectedActive = isOverlay
                ? entry.State.IsOpen && _userActivatedInOverlay.Contains(entry.Descriptor.Id)
                : entry.State.IsActive;

            if (entry.State.IsActive != expectedActive)
                SetEntryState(entry.Descriptor.Id, entry.State with { IsActive = expectedActive });
        }
    }

    public void Close(DockPanelId id, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction)
    {
        ArgumentNullException.ThrowIfNull(id);
        DockPanelEntry entry = RequireEntry(id);

        if (!entry.Descriptor.CanClose)
            throw new InvalidOperationException($"Dock panel '{id}' cannot be closed.");

        _userActivatedInOverlay.Remove(id);
        UpdateState(id, state => state with { IsOpen = false, IsActive = false }, reason);
        SanitizeOverlayActiveStates();
    }

    public void Toggle(DockPanelId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        DockPanelEntry entry = RequireEntry(id);

        if (viewport.ShouldRenderDockedPanelAsOverlay(entry))
        {
            if (entry.State.IsOpen && entry.State.IsActive)
                Close(id);
            else
                Open(id, DockLayoutChangeReason.UserAction);
            return;
        }

        if (entry.State.IsOpen)
        {
            Close(id);
            return;
        }

        Open(id);
    }

    public void SetMode(DockPanelId id, DockMode mode, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction) =>
        UpdateState(id, state => state with { Mode = mode }, reason);

    public void Resize(DockPanelId id, int width)
    {
        ArgumentNullException.ThrowIfNull(id);
        DockPanelEntry entry = RequireEntry(id);

        if (!entry.Descriptor.IsResizable)
            throw new InvalidOperationException($"Dock panel '{id}' cannot be resized.");

        int clampedWidth = Math.Clamp(value: width, min: entry.Descriptor.MinWidth, max: entry.Descriptor.MaxWidth);
        UpdateState(id, state => state with { Width = clampedWidth });
    }

    public void Activate(DockPanelId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        DockPanelEntry activeEntry = RequireEntry(id);
        bool changed = false;

        foreach (DockPanelEntry entry in entries.Values.ToArray())
        {
            if (!IsActivationGroupEntry(entry: entry, activeEntry: activeEntry))
                continue;

            bool shouldBeActive = entry.Descriptor.Id == id;
            DockPanelState nextState = entry.State with { IsActive = shouldBeActive };

            if (entry.State == nextState)
                continue;

            SetEntryState(entry.Descriptor.Id, nextState);
            changed = true;
        }

        if (changed)
            notifyChanged(DockLayoutChangeReason.UserAction);
    }

    private static bool IsSameSideGroup(DockPanelEntry entry, DockPanelEntry target) =>
        entry.Descriptor.Scope == target.Descriptor.Scope
        && entry.Descriptor.Side == target.Descriptor.Side;

    private bool IsActivationGroupEntry(DockPanelEntry entry, DockPanelEntry activeEntry) =>
        viewport.GetActivationGroupKey(entry) == viewport.GetActivationGroupKey(activeEntry);

    private DockPanelEntry RequireEntry(DockPanelId id) =>
        entries.TryGetValue(id, out DockPanelEntry? entry)
            ? entry
            : throw new KeyNotFoundException($"Dock panel '{id}' is not registered.");

    private void UpdateState(
        DockPanelId id,
        Func<DockPanelState, DockPanelState> update,
        DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction)
    {
        DockPanelEntry entry = RequireEntry(id);
        DockPanelState nextState = update(entry.State);

        if (entry.State == nextState)
            return;

        SetEntryState(id, nextState);
        notifyChanged(reason);
    }

    private void SetEntryState(DockPanelId id, DockPanelState state)
    {
        DockPanelEntry entry = RequireEntry(id);
        entries[id] = entry with { State = state };
    }
}
