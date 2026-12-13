namespace Configurator.Presentation;

using System.Collections.ObjectModel;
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

    internal DefinitionConstraintNotice DescribeConstraint(DefinitionDiagnostic diagnostic, DefinitionValidationResult validation) =>
        _lifetime.ConstraintNotices.DescribeConstraint(diagnostic, validation);
    internal IReadOnlyList<DefinitionConstraintNotice> LocalizeConstraints(IReadOnlyList<DefinitionConstraintNotice> notices) =>
        _lifetime.ConstraintNotices.LocalizeConstraints(notices);

    private sealed class ConstraintNotices(FormLifetime lifetime)
    {
        internal DefinitionConstraintNotice DescribeConstraint(DefinitionDiagnostic diagnostic, DefinitionValidationResult validation)
        {
            string id = diagnostic.ConstraintId!;
            if (ConstraintOwner(diagnostic, validation) is { } node
                && node.Schema.Keywords.TryGetProperty("x-configurator", out JsonElement metadata)
                && metadata.TryGetProperty("constraints", out JsonElement constraints))
            {
                int position = 0;
                foreach (JsonElement rule in constraints.EnumerateArray())
                {
                    if (rule.GetProperty("id").GetString() == id)
                    {
                        string prefix = node.SchemaPath + "/x-configurator/constraints/" + position.ToString(CultureInfo.InvariantCulture);
                        return ConstraintNotice(rule, id, diagnostic.Severity, prefix);
                    }
                    position++;
                }
            }
            return new(id, diagnostic.Severity, Title: id, Message: null);
        }

        private DefinitionFormIndex.Node? ConstraintOwner(DefinitionDiagnostic diagnostic, DefinitionValidationResult validation)
        {
            if (diagnostic.Location is not { } location ||
                !lifetime.Form.TryCorrectionPath(diagnostic.FieldId, location, validation, out IReadOnlyList<string> owner))
                return null;
            IReadOnlyList<string> path = diagnostic.FieldId.Length == 0 ? owner : lifetime.Form.DataPath(owner).Segments;
            return lifetime.Form.TryRootMetadata(path, out var node, out _, validation) ? node : null;
        }

        private static DefinitionConstraintNotice ConstraintNotice(JsonElement rule, string id, DefinitionDiagnosticSeverity severity, string schemaPath) =>
            new(id, severity,
                Title: rule.TryGetProperty("title", out var title) ? title.GetString() ?? id : id,
                Message: rule.TryGetProperty("message", out var message) ? message.GetString() : null)
            { SchemaPath = schemaPath };

        internal ReadOnlyCollection<DefinitionConstraintNotice> LocalizeConstraints(IReadOnlyList<DefinitionConstraintNotice> notices) =>
            notices.Count == 0 ? [] : Array.AsReadOnly(notices.Select(notice => notice.SchemaPath is not { } path ? notice
                : notice with
                {
                    Title = lifetime.Localization.Text(locale: lifetime.Form.Locale, schemaPath: path + "/title", baseText: notice.Title) ?? notice.Title,
                    Message = lifetime.Localization.Text(locale: lifetime.Form.Locale, schemaPath: path + "/message", baseText: notice.Message)
                }).ToArray());
    }
}
