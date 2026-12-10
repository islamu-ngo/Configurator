using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;

namespace Configurator.Cli;

internal static class CliCatalogueEnvironmentHandlers
{
    internal static async Task<CliCommandResult> CatalogueAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken);
        FieldDefinition[] fields = command.Operation == "list"
            ? definition.Preparation.Fields.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray()
            : definition.Preparation.Fields.Where(item => item.Id == command.Key).ToArray();
        if (command.Operation != "list" && fields.Length == 0)
            return CliResults.Failure(CliExitCode.Validation, code: "catalogue-key-unknown", path: "/key");

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            if (command.Operation == "list") writer.WriteStartArray();
            foreach (FieldDefinition field in fields)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.WriteStartObject();
                writer.WriteString(propertyName: "id", value: field.Id);
                writer.WriteString(propertyName: "type", value: field.Type);
                writer.WriteString(propertyName: "sensitivity", value: CliResults.Lower(field.Sensitivity));
                writer.WriteBoolean("required", field.Required);
                writer.WriteString(propertyName: "disclosure", value: CliResults.Lower(field.Disclosure));
                if (command.Operation == "describe")
                {
                    using JsonDocument constraints = JsonDocument.Parse(field.Constraints.GetRawText());
                    writer.WriteBoolean("conditionalActivation", constraints.RootElement.TryGetProperty("x-configurator", out var extension)
                        && extension.TryGetProperty("applicableWhen", out _));
                    writer.WriteBoolean("conditionalRequirement", definition.Preparation.Configuration.Keywords.TryGetProperty("if", out _)
                        || definition.Preparation.Configuration.Keywords.TryGetProperty("dependentRequired", out _));
                    writer.WriteBoolean("hasDefault", field.Default.HasValue);
                    writer.WriteBoolean("hasRecommendation", field.SuggestedValue.HasValue);
                }
                // Free text, defaults and choices are not public output authority.
                writer.WriteEndObject();
            }
            if (command.Operation == "list") writer.WriteEndArray();
        }
        byte[] bytes = stream.ToArray();
        CliCommandResult result = CliResults.Success([CliResults.Artifact(kind: "catalogue", mediaType: "application/json", bytes, sensitivity: "public",
            pathIntent: CliResults.PathIntent(command.Output), writeStatus: command.DryRun ? "planned" : "not-attempted")]);
        if (command.DryRun) return result;
        ledger.Plan(invocation, command, result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicCatalogue,
            bytes, invocation.Io.MaximumBytes, cancellationToken), result);
    }
}
