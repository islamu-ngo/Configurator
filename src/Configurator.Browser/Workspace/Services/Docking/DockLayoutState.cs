namespace Configurator.Browser.Services.Docking;

using Microsoft.AspNetCore.Components;

/// <summary>Manages docked and overlay panel state, clamping, and responsive degradation across shell and workspace panes.</summary>
internal sealed class DockLayoutState : IDockPanelRegistry
{
    public const int DefaultMinimumContentWidth = 420;
    public const int MobileOverlayBreakpointPx = 760;
    public const int ShellOverlayBreakpointPx = 1024;

    private readonly Dictionary<DockPanelId, DockPanelEntry> _entries = [];
    private readonly DockViewport _viewport;
    private readonly DockPanelTransitions _transitions;
    private readonly DockLayoutSnapshots _snapshots;

    public DockLayoutState()
    {
        _viewport = new DockViewport(_entries);
        _transitions = new DockPanelTransitions(_entries, _viewport, NotifyChanged);
        _snapshots = new DockLayoutSnapshots(_entries, _viewport);
    }

    public event Action? Changed;

    public DockLayoutChangeReason LastChangeReason { get; private set; } = DockLayoutChangeReason.None;

    /// <summary>Gets the most recently reported browser viewport width in CSS pixels, or 0 before measurement.</summary>
    public int ViewportWidth => _viewport.ViewportWidth;

    public bool IsMobileViewport => _viewport.IsMobileViewport;

    /// <summary>
    /// Returns true when <paramref name="scope"/> is deterministically forced into overlay presentation
    /// at the current viewport width (<c>&lt;= 760px</c> for all scopes; <c>&lt;= 1024px</c> for <see cref="DockScope.Shell"/>).
    /// </summary>
    public bool IsScopeForcedOverlay(DockScope scope) => _viewport.IsScopeForcedOverlay(scope);

    public int GetEffectiveDockedWidth(DockScope scope, DockSide side) => _viewport.GetEffectiveDockedWidth(scope, side);

    public bool ShouldRenderDockedPanelAsOverlay(DockPanelEntry entry) => _viewport.ShouldRenderDockedPanelAsOverlay(entry);

    public void Register(DockPanelDescriptor descriptor, RenderFragment content)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(content);

        descriptor = descriptor.Validate();

        if (_entries.ContainsKey(descriptor.Id))
            throw new InvalidOperationException($"Dock panel '{descriptor.Id}' is already registered.");

        DockPanelState state = CreateDefaultState(descriptor);
        _entries.Add(descriptor.Id, new DockPanelEntry(descriptor, content, state));
        NotifyChanged(DockLayoutChangeReason.Registration);
    }

    public void RegisterOrUpdate(DockPanelDescriptor descriptor, RenderFragment content)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(content);

        descriptor = descriptor.Validate();

        if (!_entries.TryGetValue(descriptor.Id, out DockPanelEntry? existing))
        {
            DockPanelState state = CreateDefaultState(descriptor);
            _entries.Add(descriptor.Id, new DockPanelEntry(descriptor, content, state));
            NotifyChanged(DockLayoutChangeReason.Registration);
            return;
        }

        DockPanelState clampedState = existing.State with
        {
            Width = Math.Clamp(value: existing.State.Width, min: descriptor.MinWidth, max: descriptor.MaxWidth),
            Order = descriptor.Order
        };
        _entries[descriptor.Id] = new DockPanelEntry(descriptor, content, clampedState);
        NotifyChanged(DockLayoutChangeReason.Refresh);
    }

    public void Unregister(DockPanelId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        _transitions.Forget(id);
        if (!_entries.Remove(id, out DockPanelEntry? removed))
            return;

        if (!_entries.Values.Any(entry => entry.Descriptor.Scope == removed.Descriptor.Scope))
            _viewport.ClearMinimumContentWidth(removed.Descriptor.Scope);

        _transitions.SanitizeOverlayActiveStates();
        NotifyChanged(DockLayoutChangeReason.Registration);
    }

    /// <summary>Removes any explicit minimum content width floor registered for <paramref name="scope"/>.</summary>
    public void ClearMinimumContentWidth(DockScope scope)
    {
        if (!_viewport.ClearMinimumContentWidth(scope))
            return;

        _transitions.SanitizeOverlayActiveStates();
        NotifyChanged(DockLayoutChangeReason.ViewportPolicy);
    }

    public IReadOnlyList<DockPanelEntry> GetPanels(DockScope scope, DockSide side)
    {
        return _entries.Values
            .Where(entry => entry.Descriptor.Scope == scope && entry.Descriptor.Side == side)
            .OrderBy(entry => entry.State.Order)
            .ThenBy(entry => entry.Descriptor.Title, StringComparer.Ordinal)
            .ToArray();
    }

    public DockPanelEntry? GetPanel(DockPanelId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return _entries.GetValueOrDefault(id);
    }

    public void Refresh() => NotifyChanged(DockLayoutChangeReason.Refresh);

    public void Open(DockPanelId id, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction) =>
        _transitions.Open(id, reason);

    /// <summary>
    /// Atomically closes sibling closable panels in the same <c>(Scope, Side)</c> group while opening
    /// and activating <paramref name="id"/> in a single state transition and change notification.
    /// </summary>
    public void OpenExclusive(DockPanelId id, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction) =>
        _transitions.OpenExclusive(id, reason);

    public void Close(DockPanelId id, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction) =>
        _transitions.Close(id, reason);

    public void Toggle(DockPanelId id) => _transitions.Toggle(id);

    public void SetMode(DockPanelId id, DockMode mode, DockLayoutChangeReason reason = DockLayoutChangeReason.UserAction) =>
        _transitions.SetMode(id, mode, reason);

    public void Resize(DockPanelId id, int width) => _transitions.Resize(id, width);

    public void Activate(DockPanelId id) => _transitions.Activate(id);

    public void UpdateViewport(int viewportWidth, bool isMobile) =>
        UpdateViewportCore(viewportWidth, isMobile, projectionChanged: false);

    public void UpdateViewport(int viewportWidth, bool isMobile, DockScope scope, int minimumContentWidth)
    {
        bool projectionChanged = _viewport.SetMinimumContentWidth(scope, minimumContentWidth);
        UpdateViewportCore(viewportWidth, isMobile: isMobile, projectionChanged: projectionChanged);
    }

    /// <summary>Updates only the minimum content width floor for <paramref name="scope"/> without altering viewport width.</summary>
    public void SetMinimumContentWidth(DockScope scope, int minimumContentWidth)
    {
        if (!_viewport.SetMinimumContentWidth(scope, minimumContentWidth))
            return;

        _transitions.SanitizeOverlayActiveStates();
        NotifyChanged(DockLayoutChangeReason.ViewportPolicy);
    }

    private void UpdateViewportCore(int viewportWidth, bool isMobile, bool projectionChanged)
    {
        bool viewportChanged = _viewport.Update(viewportWidth, isMobile);
        _transitions.SanitizeOverlayActiveStates();
        if (viewportChanged || projectionChanged)
            NotifyChanged(DockLayoutChangeReason.ViewportPolicy);
    }

    public DockLayoutSnapshot CreateSnapshot(string layoutKey, DockScope scope) =>
        _snapshots.CreateSnapshot(layoutKey, scope);

    public void RestoreSnapshot(DockLayoutSnapshot snapshot, string layoutKey, DockScope scope)
    {
        if (_snapshots.RestoreSnapshot(snapshot, layoutKey, scope))
            NotifyChanged(DockLayoutChangeReason.SnapshotRestore);
    }

    public void ResetToDefaults()
    {
        bool changed = false;

        foreach (DockPanelEntry entry in _entries.Values.ToArray())
        {
            DockPanelState defaultState = CreateDefaultState(entry.Descriptor);
            if (entry.State == defaultState)
                continue;

            _entries[entry.Descriptor.Id] = entry with { State = defaultState };
            changed = true;
        }

        if (changed)
            NotifyChanged(DockLayoutChangeReason.Reset);
    }

    private static DockPanelState CreateDefaultState(DockPanelDescriptor descriptor) =>
        new()
        {
            Id = descriptor.Id,
            IsOpen = false,
            Mode = descriptor.DefaultMode,
            Width = descriptor.DefaultWidth,
            Order = descriptor.Order,
            IsActive = false
        };

    private void NotifyChanged(DockLayoutChangeReason reason)
    {
        LastChangeReason = reason;
        Changed?.Invoke();
    }
}
