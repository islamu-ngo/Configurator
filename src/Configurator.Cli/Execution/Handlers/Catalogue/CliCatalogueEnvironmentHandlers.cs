using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliCatalogueEnvironmentHandlers
{
    internal static async Task<CliCommandResult> CatalogueAsync(CatalogueRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        FieldDefinition[] fields = command.Key is null
            ? definition.Preparation.Fields.OrderBy(item => item.Id.ToString(), StringComparer.Ordinal).ToArray()
            : definition.Preparation.Fields.Where(item => item.Id == command.Key).ToArray();
        if (command.Key is not null && fields.Length == 0)
            return CliResults.Failure(CliExitCode.Validation, code: "catalogue-key-unknown", path: "/key");

        byte[] bytes = SerializeCatalogue(command, definition, fields, cancellationToken);
        return await PublishCatalogueAsync(command, invocation, ledger, bytes, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static byte[] SerializeCatalogue(CatalogueRequest command, Definition definition, FieldDefinition[] fields,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            if (command.Key is null) writer.WriteStartArray();
            foreach (FieldDefinition field in fields)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.WriteStartObject();
                writer.WriteString(propertyName: "id", value: field.Id.ToString());
                writer.WriteString(propertyName: "type", value: field.Type);
                writer.WriteString(propertyName: "sensitivity", value: CliResults.Lower(field.Sensitivity));
                writer.WriteBoolean("required", field.Required);
                writer.WriteString(propertyName: "disclosure", value: CliResults.Lower(field.Disclosure));
                if (command.Key is not null)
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
            if (command.Key is null) writer.WriteEndArray();
        }
        return stream.ToArray();
    }

    private static async Task<CliCommandResult> PublishCatalogueAsync(CatalogueRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, byte[] bytes, CancellationToken cancellationToken)
    {
        CliCommandResult result = CliResults.Success([CliResults.Artifact(kind: "catalogue", mediaType: "application/json", bytes, sensitivity: "public",
            pathIntent: CliResults.PathIntent(command.Output), writeStatus: command.DryRun ? "planned" : "not-attempted")]);
        if (command.DryRun) return result;
        ledger.Plan(result);
        cancellationToken.ThrowIfCancellationRequested();
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicCatalogue,
            bytes, invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false), result);
    }
}
