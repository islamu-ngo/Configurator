namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

public partial class ConfigurationSectionFields
{
    internal const int DirectSliceCount = 4;
    internal const int VirtualizeRowThreshold = 16;

    [Inject] private IJSRuntime Javascript { get; set; } = null!;
    [Parameter, EditorRequired] public DefinitionFormModel Form { get; set; } = null!;
    [Parameter] public string? SectionId { get; set; }
    [Parameter] public IReadOnlyList<DefinitionFormSectionGroup> Groups { get; set; } = [];
    [Parameter] public IReadOnlyList<FieldState> Fields { get; set; } = [];
    [Parameter] public bool LiteralRoot { get; set; }
    [Parameter] public bool ContinuousMode { get; set; }
    [Parameter] public bool SectionAllRequired { get; set; }
    [Parameter] public CancellationToken MountCancellation { get; set; }
    [Parameter] public DefinitionValidationResult? Validation { get; set; }
    [Parameter] public string? FocusField { get; set; }
    [Parameter] public long FocusGeneration { get; set; }
    [Parameter] public IReadOnlyList<string> FocusPath { get; set; } = [];

    private const int FirstBatchSize = 6;
    private const int FollowingBatchSize = 10;
    private ConfigurationMountPlan _plan = ConfigurationMountPlan.Empty;
    private ConfigurationMountPlan.InitialDiscovery? _discovery;
    private long _planRevision = -1;
    private ConfigurationSectionFieldsView _fields = ConfigurationSectionFieldsView.Empty;
    private DefinitionFormModel? _observedForm;
    private DefinitionFormProjection? _observedProjection;
    private bool _observedLiteralRoot;
    private bool _observedContinuousMode;
    private CancellationToken _observedCancellation;
    private CancellationTokenSource _mountWait = new();
    private long _observedRevision = -1;
    private long _sliceTopologyVersion;
    private string? _observedFocusField;
    private long _observedFocusGeneration;
    private Task<IJSObjectReference>? _module;
    private ElementReference _mountElement;
    private long _mountGeneration;
    private long? _scheduledGeneration;
    private bool _disposed;
    private bool _renderAcknowledged;
    private bool _settlementPending;
    private bool _firstBoundaryPending = true;

    internal bool IsSettled => !Busy;

    private int PendingCount => _plan.PendingCount;
    private bool Discovering => _discovery is not null;
    private bool Busy => Discovering || PendingCount > 0 || !_renderAcknowledged;
    private bool IsCurrentMount(long generation, CancellationToken cancellation) =>
        !_disposed && !cancellation.IsCancellationRequested && generation == _mountGeneration &&
        ReferenceEquals(objA: _observedForm, objB: Form) && ReferenceEquals(objA: _observedProjection, objB: Form.Projection) &&
        _planRevision == Form.InputRevision;

    protected override void OnParametersSet()
    {
        bool replacement = !ReferenceEquals(objA: _observedForm, objB: Form);
        if (replacement) _settlementPending = false;
        var fields = new ConfigurationSectionFieldsView(Fields, ContinuousMode && !LiteralRoot);
        bool idsChanged = !fields.SameFields(_fields);
        bool viewChanged = ViewChanged(fields, idsChanged);
        bool discovering = Discovering;
        bool restart = replacement || _observedContinuousMode != ContinuousMode;
        bool reconcile = NeedsReconciliation(replacement: replacement, viewChanged: viewChanged);

        if (reconcile) ClearDiscovery();
        if (restart || idsChanged || FocusRequestChanged) ++_sliceTopologyVersion;
        _fields = fields;
        bool topologyChanged = UpdatePlan(restart: restart, reconcile: reconcile);
        bool focusChanged = FocusField is not null && FocusRequestChanged;
        UpdateGeneration(replacement: replacement, viewChanged: viewChanged, discovering: discovering,
            topologyChanged: topologyChanged, focusChanged: focusChanged);
        StartMount(replacement: replacement, topologyChanged: topologyChanged, discovering: discovering, focusChanged: focusChanged);
    }

    private bool NeedsReconciliation(bool replacement, bool viewChanged) =>
        replacement || viewChanged || _observedRevision != Form.InputRevision || _observedCancellation != MountCancellation;

    private bool FocusRequestChanged => _observedFocusField != FocusField || _observedFocusGeneration != FocusGeneration;

    private bool ViewChanged(ConfigurationSectionFieldsView fields, bool idsChanged) =>
        _observedLiteralRoot != LiteralRoot || _observedContinuousMode != ContinuousMode || idsChanged ||
        ((!ContinuousMode || fields.HasComplexField) && !ReferenceEquals(objA: _observedProjection, objB: Form.Projection));

    private void ClearDiscovery()
    {
        _discovery?.Clear();
        _discovery = null;
    }

    private bool UpdatePlan(bool restart, bool reconcile)
    {
        ConfigurationMountPlan previous = restart ? ConfigurationMountPlan.Empty : _plan;
        if (_fields.Planned.Length == 0 && !LiteralRoot)
        {
            _plan = ConfigurationMountPlan.Empty;
        }
        else if (restart)
        {
            _discovery = new();
            _plan = _discovery.Start(_fields.Planned, LiteralRoot);
        }
        else if (reconcile)
        {
            _plan = ConfigurationMountPlan.Reconcile(Form, _fields.Planned, LiteralRoot, previous);
        }

        _planRevision = Form.InputRevision;
        bool topologyChanged = !ReferenceEquals(objA: previous, objB: _plan);
        _settlementPending |= topologyChanged;
        return topologyChanged;
    }

    private bool CanReuseScalarMount(bool viewChanged, bool discovering, bool focusChanged) =>
        ReferenceEquals(objA: _observedForm, objB: Form) && !discovering && PendingCount == 0 &&
        !viewChanged && !focusChanged && _observedCancellation == MountCancellation &&
        _renderAcknowledged && _fields.Planned.Length == 0;

    private void UpdateGeneration(bool replacement, bool viewChanged, bool discovering, bool topologyChanged, bool focusChanged)
    {
        if (CanReuseScalarMount(viewChanged: viewChanged, discovering: discovering, focusChanged: focusChanged))
        {
            _observedProjection = Form.Projection;
            _observedRevision = Form.InputRevision;
        }
        else if (NeedsReconciliation(replacement: replacement, viewChanged: viewChanged) || topologyChanged || focusChanged)
        {
            ++_mountGeneration;
            RetireMountWait();
            _mountWait = CancellationTokenSource.CreateLinkedTokenSource(MountCancellation);
            _observedForm = Form;
            _observedProjection = Form.Projection;
            _observedLiteralRoot = LiteralRoot;
            _observedContinuousMode = ContinuousMode;
            _observedCancellation = MountCancellation;
            _observedRevision = Form.InputRevision;
            _renderAcknowledged = false;
        }
        _observedFocusField = FocusField;
        _observedFocusGeneration = FocusGeneration;
    }

    private void StartMount(bool replacement, bool topologyChanged, bool discovering, bool focusChanged)
    {
        if (_fields.Planned.Length == 0 && !LiteralRoot)
        {
            ClearDiscovery();
            _settlementPending = focusChanged;
            _renderAcknowledged = !focusChanged;
        }
        else if (replacement || _observedContinuousMode != ContinuousMode || (topologyChanged && !discovering) || focusChanged)
        {
            _firstBoundaryPending = true;
            MountBatch(FirstBatchSize);
        }
    }

    private void MountBatch(int maximumFields)
    {
        if (_fields.Planned.Length == 0 && !LiteralRoot) return;
        DefinitionPath? priority = FocusField is null ? null : LiteralRoot
            ? DefinitionPath.FromSegments(FocusPath)
            : DefinitionFieldId.TryParse(FocusField, out var id) && _fields.Indices.ContainsKey(id)
                ? DefinitionPath.FromSegments(new[] { Form.GetFieldEditor(FocusField).Input.Definition.Name }.Concat(FocusPath.Skip(1)))
                : null;
        if (_discovery is { } discovery)
        {
            _plan = discovery.Advance(Form, _fields.Planned, LiteralRoot, _plan, maximumFields, priority);
            if (discovery.Complete)
            {
                discovery.Clear();
                _discovery = null;
            }
        }
        else
            _plan = _plan.Admit(maximumFields, priority);
        _settlementPending |= Discovering || PendingCount > 0;
        _renderAcknowledged = false;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_disposed || _mountWait.IsCancellationRequested || _planRevision != Form.InputRevision) return;
        if (TryAcknowledgeRender() || _scheduledGeneration == _mountGeneration) return;
        long generation = _mountGeneration;
        CancellationToken cancellation = _mountWait.Token;
        _scheduledGeneration = generation;
        try
        {
            _module ??= Javascript.InvokeAsync<IJSObjectReference>("import", "./js/configuration-rendering.js").AsTask();
            IJSObjectReference module = await _module.WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
            if (!IsCurrentMount(generation, cancellation)) return;
            if (!Discovering && PendingCount == 0)
                await RevealFocusAsync(module, generation, cancellation).ConfigureAwait(continueOnCapturedContext: true);
            else
                await ContinueMountAsync(module, generation, cancellation).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    private bool TryAcknowledgeRender()
    {
        if (Discovering || PendingCount != 0 || (_settlementPending && !_renderAcknowledged)) return false;
        if (!_renderAcknowledged)
        {
            _renderAcknowledged = true;
            StateHasChanged();
        }
        return true;
    }

    private async Task RevealFocusAsync(IJSObjectReference module, long generation, CancellationToken cancellation)
    {
        await module.InvokeVoidAsync("nextTask").AsTask().WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrentMount(generation, cancellation)) return;
        await module.InvokeVoidAsync("revealFocusedControl", _mountElement, generation.ToString(CultureInfo.InvariantCulture))
            .AsTask().WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrentMount(generation, cancellation)) return;
        _settlementPending = false;
        _renderAcknowledged = true;
        _scheduledGeneration = null;
        StateHasChanged();
    }

    private async Task ContinueMountAsync(IJSObjectReference module, long generation, CancellationToken cancellation)
    {
        await module.InvokeVoidAsync(_firstBoundaryPending ? "nextFrame" : "nextTask").AsTask().WaitAsync(cancellation).ConfigureAwait(continueOnCapturedContext: true);
        if (!IsCurrentMount(generation, cancellation)) return;
        _firstBoundaryPending = false;
        MountBatch(FollowingBatchSize);
        _scheduledGeneration = null;
        StateHasChanged();
    }

    private void RetireMountWait()
    {
        _mountWait.Cancel();
        _mountWait.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        ++_mountGeneration;
        RetireMountWait();
        ClearDiscovery();
        _plan = ConfigurationMountPlan.Empty;
        _mountElement = default;
        _settlementPending = false;
        _fields = ConfigurationSectionFieldsView.Empty;
        _observedForm = null;
        _observedProjection = null;
        if (_module is not null)
        {
            IJSObjectReference module = await _module.ConfigureAwait(continueOnCapturedContext: true);
            await module.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        GC.SuppressFinalize(this);
    }
}
