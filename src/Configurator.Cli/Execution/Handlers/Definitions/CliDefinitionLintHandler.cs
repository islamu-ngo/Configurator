using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.Execution.Handlers;

internal sealed class CliDefinitionLintHandler
{
    private readonly Definition _definition;
    private readonly List<CliMachineDiagnostic> _diagnostics = [];
    private bool _limited;

    private CliDefinitionLintHandler(Definition definition) => _definition = definition;

    internal static CliCommandResult Execute(Definition definition, DefinitionLintRequest command, CancellationToken cancellationToken)
    {
        var handler = new CliDefinitionLintHandler(definition);
        handler.CheckSchema(cancellationToken);
        if (command.Quality)
            foreach (DefinitionQualityAdvisory advisory in DefinitionQualityLinter.Lint(definition.Preparation, cancellationToken))
                handler.Warn(code: advisory.Code, path: advisory.SchemaPath);
        handler.CheckArtifacts();
        return handler.Result(command.Strict);
    }

    private void CheckSchema(CancellationToken cancellationToken)
    {
        foreach (var current in CliDefinitionDiscovery.EnumerateSchema(_definition, cancellationToken))
        {
            JsonElement keywords = current.Node.Keywords;
            if (keywords.TryGetProperty("default", out _)) Warn(code: "default-is-descriptive", path: current.Path + "/default");
            if (keywords.TryGetProperty("format", out JsonElement format) && !DefinitionFormatValidator.IsKnown(format.GetString()!))
                Warn(code: "format-is-advisory", path: current.Path + "/format");
            if (_limited) break;
        }
    }

    private void CheckArtifacts()
    {
        for (int index = 0; index < _definition.Preparation.Artifacts.Count && !_limited; index++)
        {
            ArtifactDefinition artifact = _definition.Preparation.Artifacts[index];
            string path = "/artifacts/" + index.ToString(CultureInfo.InvariantCulture);
            if (artifact.ApplySemantics == DefinitionTargetUpdateMode.Unspecified) Warn(code: "target-update-unspecified", path: path + "/targetUpdateMode");
            if (artifact.Restart == DefinitionRestartRequirement.Unspecified) Warn(code: "restart-unspecified", path: path + "/restartRequirement");
        }
    }

    private CliCommandResult Result(bool strict)
    {
        bool strictFailure = !_limited && strict && _diagnostics.Count > 0;
        return CliDefinitionAuthoring.Receipt("compiled-definition", yaml: false, _definition.CanonicalBytes, status: "none", digest: _definition.Digest.Value, intent: "input") with
        {
            Exit = _limited || strictFailure ? CliExitCode.Data : CliExitCode.Success,
            Diagnostics = _diagnostics.OrderBy(item => item.Source?.SchemaPath, StringComparer.Ordinal)
                .ThenBy(item => item.Code, StringComparer.Ordinal).ToArray(),
            Readiness = _limited ? new("incomplete", missingKeys: ["lint-report-limit"], blockedKeys: [])
                : strictFailure ? new("incomplete", missingKeys: ["lint-strict-warnings"], blockedKeys: [])
                : CliResults.Ready(),
            Preparation = _limited || strictFailure ? "incomplete" : "ready"
        };
    }

    private void Warn(string code, string path)
    {
        if (_limited) return;
        if (_diagnostics.Count == 4095)
        {
            _diagnostics.Add(new(Code: "lint-report-limit", Path: "/source", Severity: "error"));
            _limited = true;
            return;
        }
        while (!_definition.Preparation.SourceMap.TryGetSpan(path, out _))
        {
            int separator = path.LastIndexOf('/');
            if (separator < 0) break;
            path = path[..separator];
        }
        CliMachineSourceLocation? source = _definition.Preparation.SourceMap.TryGetSpan(path, out var span)
            ? CliMachineSourceLocation.FromSpan(path, span) : null;
        _diagnostics.Add(new(Code: code, Path: "/source", Severity: "warning") { Source = source });
    }
}
