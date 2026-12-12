using System.Globalization;
using System.Text;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;

namespace Configurator.Cli;

internal static class CliDefinitionDiscovery
{
    internal static CliCommandResult Inspect(Definition definition, CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        var inventory = new List<CliMachineWorkflowItem>();
        (int options, int actions) = AddSelector(definition, inventory, cancellationToken);
        int suggestions = AddSuggestions(definition, inventory, cancellationToken);
        CliMachineWorkflowItem[] ordered = inventory.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        string digest = ArtifactDigest.Compute(Encoding.UTF8.GetBytes("workflow\0" + definition.Digest.Value)).Value;
        if (DigestMismatch(command, digest))
            return CliResults.Failure(CliExitCode.Data, code: "workflow-digest-mismatch", path: "/source");
        if (command.Offset > ordered.Length)
            return CliResults.Failure(CliExitCode.Data, code: "workflow-offset-invalid", path: "/source");
        var page = new CliMachineWorkflow
        {
            Offset = command.Offset,
            Limit = command.Limit,
            Total = ordered.Length,
            Digest = digest,
            OptionCount = options,
            NextActionCount = actions,
            SuggestionCount = suggestions,
            Items = ordered.Skip(command.Offset).Take(command.Limit).ToArray()
        };
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CliCommandResult result = CliResults.Success() with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "ready",
                Workflow = page
            };
            // The normal serializer is the sole wire-size oracle, including framing and envelope overhead.
            if (JsonSerializer.SerializeToUtf8Bytes(page, CliJsonContext.Default.CliMachineWorkflow).Length <= 8192
                && CliMachineOutput.Serialize(command, result, int.MaxValue).Length <= invocation.Io.MaximumOutputBytes)
                return result;
            if (page.ReturnedCount <= 1)
                return CliResults.Failure(CliExitCode.Data, code: "workflow-item-unencodable", path: "/source");
            page = page with { Items = page.Items.SkipLast(1).ToArray() };
        }
    }

    private static (int Options, int Actions) AddSelector(Definition definition, List<CliMachineWorkflowItem> inventory,
        CancellationToken cancellationToken)
    {
        int options = 0, actions = 0;
        if (definition.Preparation.Presentation?.OutputSelector is { } selector)
        {
            for (int index = 0; index < selector.Options.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DefinitionOutputOption option = selector.Options[index];
                string path = "/presentation/outputSelector/options/" + index.ToString(CultureInfo.InvariantCulture);
                inventory.Add(new(Kind: "option", Id: path, SchemaPointer: path, Conditional: false)
                {
                    OptionId = option.Value,
                    SourcePointer = SchemaPointer(selector.Location),
                    ArtifactCount = option.ArtifactIds.Count
                });
                options = checked(options + 1);
                for (int actionIndex = 0; actionIndex < option.NextActions.Count; actionIndex++)
                {
                    DefinitionOutputNextAction action = option.NextActions[actionIndex];
                    string actionPath = path + "/nextActions/" + actionIndex.ToString(CultureInfo.InvariantCulture);
                    inventory.Add(new(Kind: "next-action", Id: actionPath, SchemaPointer: actionPath, action.ProposedWhen is not null)
                    {
                        OptionId = option.Value,
                        TargetOption = action.TargetOption,
                        Priority = action.Priority
                    });
                    actions = checked(actions + 1);
                }
            }
        }
        return (options, actions);
    }

    private static int AddSuggestions(Definition definition, List<CliMachineWorkflowItem> inventory,
        CancellationToken cancellationToken)
    {
        int suggestions = 0;
        foreach (var current in EnumerateSchema(definition, cancellationToken))
        {
            if (current.Node.PresentationMetadata.SuggestedSource is { } source)
            {
                string path = current.Path + "/x-configurator/suggestedFrom";
                inventory.Add(new(Kind: "suggestion", Id: path, SchemaPointer: path, source.When is not null)
                {
                    SourcePointer = SchemaPointer(source.Location),
                    TargetPointer = current.Path
                });
                suggestions = checked(suggestions + 1);
            }
        }
        return suggestions;
    }

    private static string SchemaPointer(DefinitionPath path) => "/configuration"
        + string.Concat(path.Segments.Select(PropertySuffix));

    internal static CliCommandResult Describe(Definition definition, CliCommand command, CliInvocation invocation,
        CancellationToken cancellationToken)
    {
        IReadOnlySet<string>? selected = command.Tag is { } tag ? DefinitionTagView.Select(definition.Preparation, tag) : null;
        var fields = new List<CliMachineFieldDescription>(definition.Preparation.Fields.Count);
        DefinitionOutputReachIndex reach = definition.Preparation.OutputReach;
        foreach (FieldDefinition field in definition.Preparation.Fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selected is not null && !selected.Contains(field.Name)) continue;
            fields.Add(DescribeField(definition, field, reach));
        }

        string digest = ArtifactDigest.Compute(Encoding.UTF8.GetBytes("describe\0" + definition.Digest.Value
            + (command.Tag is null ? "" : "\0tag\0" + command.Tag))).Value;
        if (DigestMismatch(command, digest))
            return CliResults.Failure(CliExitCode.Data, code: "describe-digest-mismatch", path: "/source");
        if (command.Offset > fields.Count)
            return CliResults.Failure(CliExitCode.Data, code: "describe-offset-invalid", path: "/source");

        int limit = Math.Clamp(value: command.Limit, min: 1, max: 16);
        string[] artifactIds = definition.Preparation.Artifacts.Select(static item => item.Id).ToArray();
        var page = new CliMachineDefinitionDescription
        {
            FamilyId = definition.FamilyId.ToString("D"),
            Revision = definition.Revision,
            DefinitionDigest = definition.Digest.Value,
            ApplicationId = definition.ApplicationId,
            Profile = DefinitionProfile.Id,
            RequiredCapabilities = definition.Preparation.RequiredCapabilities,
            ArtifactIds = artifactIds,
            Locales = definition.Preparation.Locales,
            ApplicationVersions = definition.ApplicationVersions,
            EntryPoints = definition.EntryPoints,
            Offset = command.Offset,
            Limit = limit,
            Total = fields.Count,
            Digest = digest,
            Fields = fields.Skip(command.Offset).Take(limit).ToArray(),
            Tag = command.Tag
        };

        return FitDescription(command, invocation, definition, page, cancellationToken);
    }

    private static CliCommandResult FitDescription(CliCommand command, CliInvocation invocation, Definition definition,
        CliMachineDefinitionDescription page, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CliCommandResult result = CliResults.Success() with
            {
                DefinitionDigest = definition.Digest.Value,
                Preparation = "ready",
                DefinitionDescription = page
            };
            if (JsonSerializer.SerializeToUtf8Bytes(page, CliJsonContext.Default.CliMachineDefinitionDescription).Length <= 8192
                && CliMachineOutput.Serialize(command, result, int.MaxValue).Length <= invocation.Io.MaximumOutputBytes)
                return result;
            if (page.ReturnedCount <= 1)
                return CliResults.Failure(CliExitCode.Data, code: "describe-item-unencodable", path: "/source");
            page = page with { Fields = page.Fields.SkipLast(1).ToArray() };
        }
    }

    private static CliMachineFieldDescription DescribeField(Definition definition, FieldDefinition field, DefinitionOutputReachIndex reach)
    {
        DefinitionNode node = definition.Preparation.Configuration.Properties[field.Name];
        string pointer = "/configuration" + PropertySuffix(field.Name);
        bool conditionalActivation = node.Keywords.TryGetProperty("x-configurator", out JsonElement ext)
            && ext.ValueKind == JsonValueKind.Object && ext.TryGetProperty("applicableWhen", out _);
        bool conditionalRequirement = (ext.ValueKind == JsonValueKind.Object && ext.TryGetProperty("requiredWhen", out _))
            || definition.Preparation.Configuration.Keywords.TryGetProperty("if", out _)
            || definition.Preparation.Configuration.Keywords.TryGetProperty("dependentRequired", out _);
        string? acquisition = Acquisition(node);
        return new()
        {
            Id = field.Id.ToString(),
            SchemaPointer = pointer,
            Kind = node.JsonType,
            Nullable = node.IsNullable,
            Required = field.Required,
            Sensitivity = CliResults.Lower(field.Sensitivity),
            Detail = CliResults.Lower(field.Disclosure),
            PolicyDeclared = node.Secret is not null,
            ConditionalActivation = conditionalActivation,
            ConditionalRequirement = conditionalRequirement,
            HasChoices = node.OptionMetadata.Count > 0,
            OutputReach = CliResults.Lower(reach.GetReach(DefinitionPath.FromSegments([field.Name]))),
            Acquisition = acquisition
        };
    }

    private static string? Acquisition(DefinitionNode node) =>
        node.Secret is { } secret
            ? secret.Acquisition switch
            {
                DefinitionSecretAcquisition.Local => "local",
                DefinitionSecretAcquisition.Existing => "existing",
                DefinitionSecretAcquisition.Issuer => "issuer",
                _ => null
            }
            : null;

    private static bool DigestMismatch(CliCommand command, string digest) =>
        (command.Offset > 0 || command.ExpectedDetailDigest is not null) && command.ExpectedDetailDigest != digest;

    private static string PropertySuffix(string name) => "/properties/" + name
        .Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
        .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal);

    internal static IEnumerable<(DefinitionNode Node, string Path)> EnumerateSchema(
        Definition definition, CancellationToken cancellationToken)
    {
        var pending = new Stack<(DefinitionNode Node, string Path)>();
        pending.Push((definition.Preparation.Configuration, "/configuration"));
        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return current;
            foreach ((string name, DefinitionNode child) in current.Node.Properties.Reverse())
                pending.Push((child, current.Path + PropertySuffix(name)));
            if (current.Node.Items is { } items) pending.Push((items, current.Path + "/items"));
            if (current.Node.AdditionalProperties is { } map) pending.Push((map, current.Path + "/additionalProperties"));
            for (int index = current.Node.Variants.Count - 1; index >= 0; index--)
                pending.Push((current.Node.Variants[index], current.Path + "/oneOf/" + index.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
