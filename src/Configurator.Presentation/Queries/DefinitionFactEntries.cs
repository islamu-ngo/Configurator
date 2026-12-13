namespace Configurator.Presentation;

using System.Collections.ObjectModel;
using Configurator.Core.Definitions;

/// <summary>Resolves nodes once and captures only revision data for lazy discovery.</summary>
internal sealed class DefinitionFactEntries(DefinitionFormModel form, DefinitionFormIndex index,
    DefinitionValidationResult validation, DefinitionFormProgressTracker progress, DefinitionFormCorrections corrections)
{
    private readonly List<EntryState> _entries = new(validation.Nodes.Count);
    private readonly bool _hasDeployment = form.Definition.Deployment is not null;

    private readonly record struct EntryState
    {
        internal required DefinitionFormIndex.Node Metadata { get; init; }
        internal required DefinitionFormSection Section { get; init; }
        internal required DefinitionNodeState Node { get; init; }
        internal required DefinitionPath LiteralPath { get; init; }
        internal required bool InputError { get; init; }
        internal required bool Deferred { get; init; }
        internal required DefinitionAnswerOrigin Origin { get; init; }
        internal required DefinitionOutputReach Reach { get; init; }
        internal required IReadOnlyList<string> Artifacts { get; init; }
        internal required IReadOnlyList<string> BindingKeys { get; init; }
    }

    internal void Add(DefinitionNodeState node, Dictionary<DefinitionPath, DefinitionNodeState> nodes)
    {
        DefinitionFieldId? fieldId = index.FindFieldId(node.FieldId);
        DefinitionFieldId? rootId = node.Location.Segments.Count == 0 ? fieldId : null;
        IReadOnlyList<string> path;
        DefinitionPath literal;
        if (rootId is not null && index.TryGetRootDataPath(rootId, out DefinitionPath? cachedPath))
        {
            path = index.RootPaths[rootId];
            literal = cachedPath;
        }
        else if (form.TryCorrectionPath(node.FieldId, node.Location, validation, out path))
            literal = node.FieldId.Length == 0 ? DefinitionPath.FromSegments(path) : form.DataPath(path);
        else
        {
            if (node.IsObligation)
                progress.AddUnresolvedObligation(form, validation, node, form.DataPath([node.FieldId, .. node.RelativePath]));
            return;
        }

        nodes[literal] = node;
        corrections.AddNode(node, literal);
        if (!TryMetadata(node, rootId, path, out DefinitionFormIndex.Node metadata))
        {
            if (node.IsObligation) progress.AddUnresolvedObligation(form, validation, node, literal);
            return;
        }
        AddResolved(node, path, literal, metadata, fieldId: fieldId, rootId: rootId);
    }

    private bool TryMetadata(DefinitionNodeState node, DefinitionFieldId? rootId,
        IReadOnlyList<string> path, out DefinitionFormIndex.Node metadata)
    {
        if (rootId is not null)
        {
            metadata = index.Roots[rootId];
            return true;
        }
        return node.FieldId.Length == 0 ? form.TryRootMetadata(path, out metadata, out _, validation)
            : form.TryMetadataNode(path, out metadata, out _, validation);
    }

    private void AddResolved(DefinitionNodeState node, IReadOnlyList<string> path, DefinitionPath literal,
        DefinitionFormIndex.Node metadata, DefinitionFieldId? fieldId, DefinitionFieldId? rootId)
    {
        DefinitionFormSection section = progress.SingleSection ?? index.ResolveSection(literal) ?? form.Sections[0];
        bool inputError = progress.HasPrefixInputError(node);
        bool deferred = !inputError && IsDeferredLeaf(node, metadata);
        DefinitionAnswerOrigin origin = rootId is not null
            ? form.RootFieldAnswerOrigin(rootId, literal, inputError, validation)
            : node.FieldId.Length == 0
                ? form.RootAnswerOrigin(path, validation)
                : form.AnswerOrigin(path, validation);
        bool isSelector = node.IsActive && _hasDeployment && fieldId is not null && form.IsConfigurationSelectorRoot(fieldId, validation);
        progress.AddResolvedNode(node, literal, section.Id, origin, isSelector: isSelector, deferred: deferred);
        var binding = index.OutputReach.GetBindings(literal);
        _entries.Add(new EntryState
        {
            Metadata = metadata,
            Section = section,
            Node = node,
            LiteralPath = literal,
            InputError = inputError,
            Deferred = deferred,
            Origin = origin,
            Reach = binding.Reach,
            Artifacts = binding.ArtifactIds,
            BindingKeys = binding.BindingKeys
        });
    }

    private static bool IsDeferredLeaf(DefinitionNodeState node, DefinitionFormIndex.Node metadata) =>
        node.IsObligation && node.IsMissing && node.Sensitivity == FieldSensitivity.Secret &&
        metadata.Schema.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);

    internal (Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> Entries,
        Lazy<IReadOnlyDictionary<string, DefinitionPath>> LiteralPaths,
        Lazy<IReadOnlySet<DefinitionPath>> RelevantPaths) Capture(IReadOnlySet<DefinitionFieldId> activeFields)
    {
        EntryState[] capturedEntries = _entries.ToArray();
        var entriesWithPaths = CreateEntries(capturedEntries, index, activeFields);
        return (new(() => entriesWithPaths.Value.Entries),
            new(() => entriesWithPaths.Value.LiteralPaths),
            CreateRelevantPaths(capturedEntries, index));
    }

    private static Lazy<(IReadOnlyList<DefinitionDiscoveryEntry> Entries, IReadOnlyDictionary<string, DefinitionPath> LiteralPaths)> CreateEntries(
        EntryState[] entries,
        DefinitionFormIndex index, IReadOnlySet<DefinitionFieldId> activeFields) =>
        new(() =>
        {
            var list = new DefinitionDiscoveryEntry[entries.Length];
            var paths = new Dictionary<string, DefinitionPath>(entries.Length, StringComparer.Ordinal);
            for (int i = 0; i < entries.Length; i++)
            {
                EntryState entry = entries[i];
                var item = new DefinitionDiscoveryEntry(
                    entry.Metadata, entry.Section, entry.Node, inputError: entry.InputError, deferred: entry.Deferred, entry.Origin,
                    entry.Reach, artifacts: entry.Artifacts, bindingKeys: entry.BindingKeys, controllers: entry.Node.IsActive ? [] :
                        ActiveControllers(entry.Metadata, index, activeFields));
                list[i] = item;
                paths[DefinitionFormFacts.SafePathKey(entry.Node.FieldId, entry.Node.RelativePath)] = entry.LiteralPath;
            }
            return (Array.AsReadOnly(list), new ReadOnlyDictionary<string, DefinitionPath>(paths));
        });

    private static bool IsRelevant(EntryState entry) =>
        entry.Node.IsActive && (entry.Node.IsRequired || entry.Node.HasError || entry.InputError || entry.Deferred ||
            entry.Node.IsProvided || entry.Origin == DefinitionAnswerOrigin.Defaulted);

    private static Lazy<IReadOnlySet<DefinitionPath>> CreateRelevantPaths(EntryState[] entries, DefinitionFormIndex index) =>
        new(() =>
        {
            var paths = new HashSet<DefinitionPath>();
            foreach (EntryState entry in entries)
            {
                DefinitionNodeState node = entry.Node;
                if (!IsRelevant(entry)) continue;
                paths.Add(index.PathKey(index.RootPath(node.FieldId)));
                for (int length = 1; length <= node.RelativePath.Count; length++)
                {
                    string[] prefix = new string[length + 1];
                    prefix[0] = node.FieldId;
                    for (int segmentIndex = 0; segmentIndex < length; segmentIndex++)
                        prefix[segmentIndex + 1] = node.RelativePath[segmentIndex];
                    paths.Add(index.PathKey(prefix));
                }
            }
            return paths;
        });

    private static ReadOnlyCollection<string> ActiveControllers(DefinitionFormIndex.Node node,
        DefinitionFormIndex index, IReadOnlySet<DefinitionFieldId> activeFields)
    {
        var controllers = new HashSet<DefinitionFieldId>();
        var visited = new HashSet<DefinitionFieldId>();
        var pending = new Stack<DefinitionFormIndex.Node>();
        for (DefinitionFormIndex.Node? ancestor = node; ancestor is not null; ancestor = ancestor.Parent)
            pending.Push(ancestor);
        while (pending.TryPop(out DefinitionFormIndex.Node? metadata))
        {
            foreach (string name in metadata.ControllerNames)
            {
                if (!index.FieldIdsByName.TryGetValue(name, out DefinitionFieldId? fieldId) || !visited.Add(fieldId)) continue;
                if (activeFields.Contains(fieldId)) controllers.Add(fieldId);
                else pending.Push(index.Roots[fieldId]);
            }
        }
        return Array.AsReadOnly(controllers.Select(id => id.ToString()).Order(StringComparer.Ordinal).ToArray());
    }
}
