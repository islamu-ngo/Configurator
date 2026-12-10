namespace Configurator.Presentation;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Localized public guidance for an admitted, failed relationship.</summary>
public sealed record DefinitionConstraintNotice(string Id, DefinitionDiagnosticSeverity Severity, string Title, string? Message)
{
    internal string? SchemaPath { get; init; }
}

public sealed partial class DefinitionFormModel
{
    internal DefinitionConstraintNotice DescribeConstraint(DefinitionDiagnostic diagnostic, DefinitionValidationResult validation)
    {
        string id = diagnostic.ConstraintId!;
        if (diagnostic.Location is { } location
            && TryCorrectionPath(diagnostic.FieldId, location, validation, out IReadOnlyList<string> owner)
            && TryRootMetadata(diagnostic.FieldId.Length == 0 ? owner : DataPath(owner).Segments, out var node, out _, validation)
            && node.Schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
            && metadata.TryGetProperty("constraints", out JsonElement constraints))
        {
            int position = 0;
            foreach (JsonElement rule in constraints.EnumerateArray())
            {
                if (rule.GetProperty("id").GetString() == id)
                {
                    string prefix = node.SchemaPath + "/x-configurator/constraints/" + position.ToString(CultureInfo.InvariantCulture);
                    return new(id, diagnostic.Severity,
                        Title: rule.TryGetProperty("title", out var title) ? title.GetString() ?? id : id,
                        Message: rule.TryGetProperty("message", out var message) ? message.GetString() : null)
                    {
                        SchemaPath = prefix
                    };
                }
                position++;
            }
        }
        return new(id, diagnostic.Severity, Title: id, Message: null);
    }

    internal IReadOnlyList<DefinitionConstraintNotice> LocalizeConstraints(IReadOnlyList<DefinitionConstraintNotice> notices) =>
        notices.Count == 0 ? [] : Array.AsReadOnly(notices.Select(notice => notice.SchemaPath is not { } path ? notice
            : notice with
            {
                Title = _localization.Text(locale: Locale, schemaPath: path + "/title", baseText: notice.Title) ?? notice.Title,
                Message = _localization.Text(locale: Locale, schemaPath: path + "/message", baseText: notice.Message)
            }).ToArray());
}
