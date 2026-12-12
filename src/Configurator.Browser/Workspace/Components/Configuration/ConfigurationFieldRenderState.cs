namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Coordinates shared by full and compact editors. The cache snapshots both paths before retaining them.</summary>
internal readonly record struct ConfigurationFieldRenderInput
{
    internal required DefinitionFormModel Form { get; init; }
    internal required DefinitionNode Schema { get; init; }
    internal required DefinitionValidationResult? Validation { get; init; }
    internal required string Identity { get; init; }
    internal required DefinitionPath Location { get; init; }
    internal required bool? RequiredOverride { get; init; }
    internal required bool SectionAllRequired { get; init; }
    internal required bool InheritedSecret { get; init; }
    internal required string? TitleOverride { get; init; }
    internal required bool FocusFirstControl { get; init; }
    internal required long FocusGeneration { get; init; }
    internal required IReadOnlyList<string> FocusPath { get; init; }
    internal required IReadOnlyList<string> Path { get; init; }
}

/// <summary>
/// A skipped render may accept a callback from the previous DOM only for the exact revision verified here.
/// A change of form, field, focus request, visible diagnostic or scalar stamp forces a new render.
/// </summary>
internal sealed class ConfigurationFieldRenderState
{
    private ConfigurationFieldRenderInput _rendered;
    private DefinitionScalarFieldStamp _stamp;
    private long _renderedRevision = -1;
    private long _synchronizedRevision = -1;
    private DefinitionFormModel? _verifiedForm;
    private DefinitionValidationResult? _verifiedValidation;
    private long _verifiedStampEpoch = -1;
    private long _verifiedInputRevision = -1;
    private long _verifiedRootEpoch = -1;
    private string[] _focusPath = [];
    private string[] _path = [];
    private string _fieldPathKey = string.Empty;
    private Dictionary<string, string[]>? _childPaths;

    internal bool Suppressed { get; private set; }
    internal DefinitionFormModel? RenderedForm => _rendered.Form;

    internal bool IsSynchronized(long expectedRevision, long currentRevision) =>
        currentRevision == expectedRevision ||
        (Suppressed && expectedRevision == _renderedRevision && currentRevision == _synchronizedRevision);

    internal void Invalidate()
    {
        Suppressed = false;
        _synchronizedRevision = -1;
    }

    internal void Clear()
    {
        _verifiedForm = null;
        _rendered = default;
        Invalidate();
    }

    internal bool TrySuppress(in ConfigurationFieldRenderInput input, bool eligible)
    {
        Suppressed = eligible && _stamp.SupportsSkip && MatchesBinding(input) && MatchesDisplay(input) && Verify(input);
        if (Suppressed) _synchronizedRevision = input.Form.InputRevision;
        return Suppressed;
    }

    private bool MatchesBinding(in ConfigurationFieldRenderInput input) =>
        input.Path.Count != 0 && input.Schema.Secret is null &&
        ReferenceEquals(objA: _rendered.Form, objB: input.Form) &&
        ReferenceEquals(objA: _rendered.Schema, objB: input.Schema) &&
        _rendered.Identity == input.Identity &&
        Equals(objA: _rendered.Location, objB: input.Location) &&
        !ConfigurationFieldRenderComparison.PathChangedFrom(_path, input.Path);

    private bool MatchesDisplay(in ConfigurationFieldRenderInput input) =>
        _rendered.RequiredOverride == input.RequiredOverride &&
        _rendered.SectionAllRequired == input.SectionAllRequired &&
        _rendered.InheritedSecret == input.InheritedSecret &&
        string.Equals(a: _rendered.TitleOverride, b: input.TitleOverride, StringComparison.Ordinal) &&
        _rendered.FocusFirstControl == input.FocusFirstControl;

    private bool Verify(in ConfigurationFieldRenderInput input)
    {
        if (input.FocusFirstControl && (_rendered.FocusGeneration != input.FocusGeneration ||
            ConfigurationFieldRenderComparison.PathChangedFrom(_focusPath, input.FocusPath)))
            return InvalidateVerification();
        if (AlreadyVerified(input)) return true;
        if (!ReferenceEquals(objA: _rendered.Validation, objB: input.Validation) &&
            !ConfigurationFieldRenderComparison.SameDiagnosticsForField(input.Path[0], previous: _rendered.Validation, current: input.Validation))
            return InvalidateVerification();

        DefinitionScalarFieldStamp next = input.Form.GetScalarFieldRenderStamp(input.Path, input.InheritedSecret);
        if (!next.SupportsSkip || !next.Equals(_stamp)) return InvalidateVerification();
        RememberVerification(input);
        return true;
    }

    private bool InvalidateVerification()
    {
        _verifiedForm = null;
        return false;
    }

    private bool AlreadyVerified(in ConfigurationFieldRenderInput input)
    {
        if (!ReferenceEquals(objA: _verifiedForm, objB: input.Form) ||
            !ReferenceEquals(objA: _verifiedValidation, objB: input.Validation)) return false;
        if (input.Path.Count == 1 && _verifiedRootEpoch > 0 && input.Form.GetRootScalarEpoch(input.Path[0]) == _verifiedRootEpoch)
            return true;
        return input.Form.ScalarStampEpoch == _verifiedStampEpoch && input.Form.InputRevision == _verifiedInputRevision;
    }

    private void RememberVerification(in ConfigurationFieldRenderInput input)
    {
        _verifiedForm = input.Form;
        _verifiedStampEpoch = input.Form.ScalarStampEpoch;
        _verifiedInputRevision = input.Form.InputRevision;
        _verifiedRootEpoch = input.Path.Count == 1 ? input.Form.GetRootScalarEpoch(input.Path[0]) : -1L;
        _verifiedValidation = input.Validation;
    }

    internal void Remember(in ConfigurationFieldRenderInput input, bool stampScalar)
    {
        _focusPath = input.FocusFirstControl && input.FocusPath.Count != 0 ? input.FocusPath.ToArray() : [];
        if (ConfigurationFieldRenderComparison.PathChangedFrom(_path, input.Path))
        {
            _path = input.Path.ToArray();
            _fieldPathKey = string.Join('.', _path);
            _childPaths?.Clear();
        }
        _rendered = input with { Path = _path, FocusPath = _focusPath };
        _renderedRevision = input.Form.InputRevision;
        _stamp = stampScalar ? input.Form.GetScalarFieldRenderStamp(input.Path, input.InheritedSecret) : default;
        if (_stamp.SupportsSkip) RememberVerification(input);
        else _verifiedForm = null;
    }

    internal string FieldPathKey(IReadOnlyList<string> path) =>
        _path.Length == path.Count && _fieldPathKey.Length > 0 ? _fieldPathKey : string.Join('.', path);

    internal IReadOnlyList<string> Snapshot(IReadOnlyList<string> path) =>
        _path.Length == path.Count ? _path : path.ToArray();

    internal string[] ChildPath(IReadOnlyList<string> path, string segment)
    {
        if (_path.Length != path.Count) return [.. path, segment];
        _childPaths ??= new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (_childPaths.TryGetValue(segment, out string[]? cached)) return cached;
        return _childPaths[segment] = [.. _path, segment];
    }
}
