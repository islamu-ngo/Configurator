using Configurator.Core.Definitions;

namespace Configurator.Cli.Execution.Requests;

internal sealed record SchemaExportRequest(string SchemaKind, string? Output, bool DryRun);
internal sealed record CatalogueRequest(string Definition, DefinitionFieldId? Key, string? Output, bool DryRun);
