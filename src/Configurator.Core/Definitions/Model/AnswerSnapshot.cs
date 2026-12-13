namespace Configurator.Core.Definitions;

using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;

public sealed class AnswerSnapshot
{
    private readonly ReadOnlyDictionary<string, JsonElement> _values;
    private readonly FrozenSet<DefinitionPath> _omitted;

    public AnswerSnapshot(long inputRevision, IReadOnlyDictionary<string, JsonElement> values,
        IEnumerable<DefinitionPath>? omitted = null)
        : this(CreateState(inputRevision, values ?? throw new ArgumentNullException(nameof(values)), omitted))
    {
    }

    private AnswerSnapshot((long Revision, Dictionary<string, JsonElement> Values, FrozenSet<DefinitionPath> Omitted) state)
    {
        InputRevision = state.Revision;
        _values = new(state.Values);
        _omitted = state.Omitted;
    }

    internal static async ValueTask<AnswerSnapshot> CreateAsync(long inputRevision,
        IReadOnlyDictionary<string, JsonElement> values, IEnumerable<DefinitionPath>? omitted,
        Func<CancellationToken, ValueTask> cooperativeYield, CancellationToken cancellationToken) =>
        new(await CreateStateAsync(inputRevision, values, omitted, cooperativeYield, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false));

    private static (long Revision, Dictionary<string, JsonElement> Values, FrozenSet<DefinitionPath> Omitted)
        CreateState(long inputRevision, IReadOnlyDictionary<string, JsonElement> values, IEnumerable<DefinitionPath>? omitted)
    {
        ValidateInputs(inputRevision, values, CancellationToken.None);
        var builder = new SnapshotBuilder();
        try
        {
            builder.Budget.Node(1);
            foreach ((string key, JsonElement value) in values)
            {
                builder.ChargeValue(key, value);
                builder.Add(key, DefinitionJson.Canonicalize(value, builder.Budget, Composition.CompositionKeyPolicy.Exact, 2));
            }
            return (inputRevision, builder.Values, builder.FreezeOmissions(omitted, CancellationToken.None));
        }
        catch (Composition.CompositionException)
        {
            throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
        }
    }

    private static async ValueTask<(long Revision, Dictionary<string, JsonElement> Values, FrozenSet<DefinitionPath> Omitted)>
        CreateStateAsync(long inputRevision, IReadOnlyDictionary<string, JsonElement> values,
            IEnumerable<DefinitionPath>? omitted, Func<CancellationToken, ValueTask> cooperativeYield,
            CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        ValidateInputs(inputRevision, values, cancellationToken);
        var builder = new SnapshotBuilder();
        try
        {
            builder.Budget.Node(1);
            foreach ((string key, JsonElement value) in values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                builder.ChargeValue(key, value);
                byte[] canonical = await DefinitionJson.CanonicalizeAsync(value, cooperativeYield, builder.Budget,
                    Composition.CompositionKeyPolicy.Exact, 2, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                builder.Add(key, canonical);
            }
            return (inputRevision, builder.Values, builder.FreezeOmissions(omitted, cancellationToken));
        }
        catch (Composition.CompositionException)
        {
            throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
        }
    }

    private static void ValidateInputs(long inputRevision, IReadOnlyDictionary<string, JsonElement> values,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputRevision);
        cancellationToken.ThrowIfCancellationRequested();
        if (values.Count > Composition.CompositionLimits.DefaultMappingEntries)
            throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
    }

    private sealed class SnapshotBuilder
    {
        private int _bytes = 2;
        internal Dictionary<string, JsonElement> Values { get; } = new(StringComparer.Ordinal);
        internal Composition.CompositionBudget Budget { get; } = new(Composition.CompositionLimits.Default);

        internal void ChargeValue(string key, JsonElement value)
        {
            DefinitionProfile.ValidateScalar(key);
            Budget.Scalar(key);
            if (value.ValueKind == JsonValueKind.Undefined) throw new DefinitionException(DefinitionDiagnosticCodes.AnswerInvalid);
        }

        internal void Add(string key, byte[] canonical)
        {
            try
            {
                ChargeBytes(canonical.Length + JsonSerializer.SerializeToUtf8Bytes(key, CoreJsonContext.Default.String).Length + 2);
                using JsonDocument parsed = JsonDocument.Parse(canonical);
                Values.Add(key, parsed.RootElement.Clone());
            }
            finally { CryptographicOperations.ZeroMemory(canonical); }
        }

        internal FrozenSet<DefinitionPath> FreezeOmissions(IEnumerable<DefinitionPath>? omitted, CancellationToken cancellationToken)
        {
            var suppressed = new HashSet<DefinitionPath>();
            foreach (DefinitionPath path in omitted ?? [])
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (suppressed.Count == Composition.CompositionLimits.DefaultSequenceEntries)
                    throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
                ArgumentNullException.ThrowIfNull(path);
                string pointer = path.ToPointer();
                Budget.Scalar(pointer);
                ChargeBytes(JsonSerializer.SerializeToUtf8Bytes(pointer, CoreJsonContext.Default.String).Length + 1);
                if (!suppressed.Add(path) || HasSuppliedValue(path))
                    throw new DefinitionException(DefinitionDiagnosticCodes.AnswerOmission);
            }
            foreach (DefinitionPath path in suppressed)
            {
                string reference = path.ToPointer();
                for (int position = 1; position < reference.Length; position++)
                    if (reference[position] == '/' && suppressed.Contains(DefinitionPath.Parse(reference[..position])))
                        throw new DefinitionException(DefinitionDiagnosticCodes.AnswerOmission);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return suppressed.ToFrozenSet();
        }

        private void ChargeBytes(int count)
        {
            _bytes += count;
            if (_bytes > Composition.CompositionLimits.DefaultAggregateSourceBytes)
                throw new DefinitionException(DefinitionDiagnosticCodes.AnswerLimit);
        }

        private bool HasSuppliedValue(DefinitionPath path)
        {
            if (path.Segments.Count == 0) return true;
            if (!Values.TryGetValue(path.Segments[0], out JsonElement value)) return false;
            for (int index = 1; index < path.Segments.Count; index++)
            {
                if (value.ValueKind == JsonValueKind.Object)
                {
                    if (!value.TryGetProperty(path.Segments[index], out value)) return false;
                }
                else if (value.ValueKind == JsonValueKind.Array && path.TryGetArrayIndex(index, out int position)
                    && position < value.GetArrayLength()) value = value[position];
                else return false;
            }
            return true;
        }
    }

    public long InputRevision { get; }
    public IReadOnlyDictionary<string, JsonElement> Values => _values;
    public IReadOnlySet<DefinitionPath> Omitted => _omitted;
    public override string ToString() => $"{nameof(AnswerSnapshot)}:Revision={InputRevision}:Count={_values.Count}";
}
