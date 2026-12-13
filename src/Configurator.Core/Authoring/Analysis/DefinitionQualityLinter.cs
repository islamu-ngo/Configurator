namespace Configurator.Core.Definitions.Authoring;

using System.Globalization;
using System.Text.Json;

/// <summary>One authoring quality finding: a stable code and the runtime schema path it concerns.</summary>
public sealed record DefinitionQualityAdvisory(string Code, string SchemaPath);

/// <summary>
/// Reports authoring quality advisories for an admitted definition. Advisories never change admission: they flag
/// operator-facing text that echoes raw identifiers or exporter internals, missing guidance, formatting hints,
/// ungrouped dense required sections, duplicate choice explanations, and unreachable layout.
/// </summary>
public static class DefinitionQualityLinter
{
    private const int MaximumUngroupedRequiredLeaves = 12;

    /// <summary>Stable advisory codes, in reporting order.</summary>
    public static IReadOnlyList<string> Codes { get; } = Array.AsReadOnly(new[]
    {
        "raw-identifier-title", "verbatim-choice-label", "jsonpath-description", "exporter-diagnostic-description",
        "missing-deprecation-message", "missing-section-description", "required-secret-missing-guidance",
        "secret-missing-acquisition-guidance", "required-setting-missing-guidance", "choice-missing-guidance",
        "choice-duplicate-explanation", "description-missing-format-hint", "section-high-required-density",
        "unreferenced-journey-section", "output-option-missing-description", "output-selector-missing-next-actions",
        "constraint-missing-message", "weak-secret-boolean", "weak-secret-length", "field-not-written"
    });

    public static IReadOnlyList<DefinitionQualityAdvisory> Lint(PreparationDefinition definition, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var advisories = new List<DefinitionQualityAdvisory>();
        CheckOutputReach(definition, advisories, cancellationToken);
        HashSet<DefinitionPath> requiredLeaves = CheckConfiguration(definition.Configuration, advisories, cancellationToken);
        CheckPresentation(definition, requiredLeaves, advisories);
        return advisories.AsReadOnly();
    }

    private static void CheckOutputReach(
        PreparationDefinition definition, List<DefinitionQualityAdvisory> advisories, CancellationToken cancellationToken)
    {
        HashSet<DefinitionPath> deploymentControls = DeploymentControls(definition);
        foreach (FieldDefinition field in definition.Fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!field.Required) continue;
            DefinitionPath path = DefinitionPath.FromSegments([field.Name]);
            if (definition.OutputReach.GetReach(path) == DefinitionOutputReach.Never
                && !(deploymentControls.Count > 0 && Leaves(definition.Configuration, path).All(deploymentControls.Contains)))
                advisories.Add(new(Code: "field-not-written", SchemaPath: "/configuration/properties/" + Escape(field.Name)));
        }
    }

    private static HashSet<DefinitionPath> DeploymentControls(PreparationDefinition definition)
    {
        var deploymentControls = new HashSet<DefinitionPath>();
        if (definition.Deployment is { } deployment)
        {
            deploymentControls.Add(deployment.RecipePath);
            deploymentControls.Add(deployment.ScopePath);
            if (deployment.When is { } when)
                foreach (DefinitionPath path in DefinitionValidator.ConditionReferencePaths(when, "root"))
                    deploymentControls.Add(path);
        }
        return deploymentControls;
    }

    private readonly struct PendingNode(DefinitionNode node, string path, FieldSensitivity inherited)
    {
        internal DefinitionNode Node { get; } = node;
        internal string Path { get; } = path;
        internal FieldSensitivity Inherited { get; } = inherited;
        internal string? Name { get; init; }
        internal DefinitionPath? RequiredPath { get; init; }
        internal bool RequiresGuidance { get; init; }
    }

    private static HashSet<DefinitionPath> CheckConfiguration(
        DefinitionNode configuration, List<DefinitionQualityAdvisory> advisories, CancellationToken cancellationToken)
    {
        var requiredLeaves = new HashSet<DefinitionPath>();
        var pending = new Stack<PendingNode>();
        pending.Push(new(configuration, "/configuration", FieldSensitivity.Public)
        {
            RequiredPath = DefinitionPath.Parse(""),
            RequiresGuidance = true
        });
        while (pending.TryPop(out PendingNode current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sensitivity = (FieldSensitivity)Math.Max(
                val1: (int)current.Inherited, val2: (int)FieldDefinition.SensitivityOf(current.Node));
            DefinitionNodeQuality.Check(current.Node, name: current.Name, path: current.Path,
                current.RequiresGuidance, sensitivity, advisories);
            bool leaf = current.Node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence);
            if (leaf && current.RequiredPath is { Segments.Count: > 0 } requiredPath)
                requiredLeaves.Add(requiredPath);
            PushChildren(current, sensitivity, pending);
        }
        return requiredLeaves;
    }

    private static void PushChildren(PendingNode current, FieldSensitivity sensitivity, Stack<PendingNode> pending)
    {
        PushProperties(current, sensitivity, pending);
        if (current.Node.Items is { } items)
            pending.Push(new(items, current.Path + "/items", sensitivity));
        if (current.Node.AdditionalProperties is { } map)
            pending.Push(new(map, current.Path + "/additionalProperties", sensitivity));
        for (int index = current.Node.Variants.Count - 1; index >= 0; index--)
            pending.Push(new(current.Node.Variants[index],
                current.Path + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture), sensitivity));
    }

    private static void PushProperties(PendingNode current, FieldSensitivity sensitivity, Stack<PendingNode> pending)
    {
        HashSet<string>? conditionalTargets = CollectConditionalRequiredTargets(current.Node.Keywords);
        foreach (string name in current.Node.OrderedPropertyNames.Reverse())
        {
            DefinitionNode child = current.Node.Properties[name];
            bool locallyRequired = current.Node.RequiredSet.Contains(name);
            DefinitionPath? childPath = locallyRequired && current.RequiredPath is { } parent
                ? DefinitionPath.FromSegments([.. parent.Segments, name]) : null;
            bool requiresGuidance = locallyRequired
                || (conditionalTargets is not null && conditionalTargets.Contains(name))
                || HasRequiredWhen(child.Keywords);
            pending.Push(new(child, current.Path + "/properties/" + Escape(name), sensitivity)
            {
                Name = name,
                RequiredPath = childPath,
                RequiresGuidance = requiresGuidance
            });
        }
    }

    private static void CheckPresentation(
        PreparationDefinition definition, HashSet<DefinitionPath> requiredLeaves, List<DefinitionQualityAdvisory> advisories)
    {
        if (definition.Presentation is { } presentation)
        {
            if (presentation.OutputSelector is { Options.Count: > 1 } selector)
                CheckOutputSelector(selector, advisories);
            var reachable = presentation.Experiences.SelectMany(journey => journey.Sections).ToHashSet(StringComparer.Ordinal);
            for (int index = 0; index < presentation.Sections.Count; index++)
            {
                DefinitionSection section = presentation.Sections[index];
                string path = "/presentation/sections/" + index.ToString(CultureInfo.InvariantCulture);
                if (section.Description is null) advisories.Add(new(Code: "missing-section-description", SchemaPath: path));
                if (CountUngroupedRequiredLeaves(section, requiredLeaves) > MaximumUngroupedRequiredLeaves)
                    advisories.Add(new(Code: "section-high-required-density", SchemaPath: path));
                // Deployment selectors have dedicated recipe and scope controls; a section of only them needs no journey.
                if (!reachable.Contains(section.Id) && !SelectorsOnly(definition, section))
                    advisories.Add(new(Code: "unreferenced-journey-section", SchemaPath: path));
            }
        }
    }

    private static void CheckOutputSelector(DefinitionOutputSelector selector, List<DefinitionQualityAdvisory> advisories)
    {
        if (selector.Options.All(option => option.NextActions.Count == 0))
            advisories.Add(new(Code: "output-selector-missing-next-actions", SchemaPath: "/presentation/outputSelector"));
        for (int index = 0; index < selector.Options.Count; index++)
            if (selector.Options[index].Description is null)
                advisories.Add(new(Code: "output-option-missing-description",
                    SchemaPath: "/presentation/outputSelector/options/" + index.ToString(CultureInfo.InvariantCulture)));
    }

    private static HashSet<string>? CollectConditionalRequiredTargets(JsonElement keywords)
    {
        HashSet<string>? targets = null;
        if (keywords.TryGetProperty("if", out _))
        {
            AddRequiredFromBranch(keywords, "then", ref targets);
            AddRequiredFromBranch(keywords, "else", ref targets);
        }
        if (keywords.TryGetProperty("dependentRequired", out JsonElement dependencies)
            && dependencies.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty dependency in dependencies.EnumerateObject())
            {
                if (dependency.Value.ValueKind != JsonValueKind.Array) continue;
                foreach (JsonElement target in dependency.Value.EnumerateArray())
                    if (target.ValueKind == JsonValueKind.String && target.GetString() is { } name)
                        (targets ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
            }
        }
        return targets;

    }

    private static void AddRequiredFromBranch(JsonElement parent, string branchName, ref HashSet<string>? targets)
    {
        if (!parent.TryGetProperty(branchName, out JsonElement branch)
            || branch.ValueKind != JsonValueKind.Object
            || !branch.TryGetProperty("required", out JsonElement required)
            || required.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement item in required.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } name)
                (targets ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
    }

    private static bool HasRequiredWhen(JsonElement keywords) =>
        keywords.TryGetProperty("x-configurator", out JsonElement extension)
        && extension.ValueKind == JsonValueKind.Object
        && extension.TryGetProperty("requiredWhen", out _);

    private static int CountUngroupedRequiredLeaves(DefinitionSection section, HashSet<DefinitionPath> requiredLeaves)
    {
        if (section.Paths.Count == 0 || requiredLeaves.Count == 0) return 0;
        var groupedPaths = section.Groups.SelectMany(group => group.Paths).ToArray();
        int ungrouped = 0;
        foreach (DefinitionPath leaf in requiredLeaves)
        {
            if (!section.Paths.Any(path => path.IsPrefixOf(leaf))) continue;
            if (groupedPaths.Any(path => path.IsPrefixOf(leaf))) continue;
            ungrouped++;
        }
        return ungrouped;
    }

    /// <summary>True when every value a section reaches is a deployment recipe or scope selector.</summary>
    private static bool SelectorsOnly(PreparationDefinition definition, DefinitionSection section)
    {
        if (definition.Deployment is not { } deployment || section.Paths.Count == 0) return false;
        return section.Paths.All(location => Leaves(definition.Configuration, location)
            .All(path => path == deployment.RecipePath || path == deployment.ScopePath));
    }

    private static List<DefinitionPath> Leaves(DefinitionNode root, DefinitionPath location)
    {
        DefinitionNode node = root;
        foreach (string segment in location.Segments)
            if (!node.Properties.TryGetValue(segment, out node!)) return [location];
        if (node.Type != DefinitionNodeType.Mapping || node.Properties.Count == 0) return [location];
        var leaves = new List<DefinitionPath>();
        foreach (string name in node.Properties.Keys)
            leaves.AddRange(Leaves(root, DefinitionPath.FromSegments([.. location.Segments, name])));
        return leaves;
    }

    private static string Escape(string name) =>
        name.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal).Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);
}
