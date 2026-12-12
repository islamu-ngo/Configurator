namespace Configurator.Core.Definitions;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using static Configurator.Core.Definitions.DefinitionAdmission;

internal static class DefinitionPresentationAdmission
{
    internal static DefinitionPresentation Admit(JsonElement presentation, DefinitionNode root, JsonElement artifacts,
        SortedSet<string> capabilities)
    {
        Only(presentation, "sections", "journeys", "defaultJourney", "navigation", "outputSelector");
        if (presentation.TryGetProperty("navigation", out _)) Choice(presentation, "navigation", "wizard", "sections");
        var sectionIds = new HashSet<string>(StringComparer.Ordinal);
        var sections = AdmitSections(presentation.GetProperty("sections"), sectionIds, root, capabilities);
        ValidateJourneys(presentation, sectionIds, root, capabilities);
        DefinitionOutputSelector? outputSelector = presentation.TryGetProperty("outputSelector", out var selector)
            ? new OutputSelectorAdmission(root, artifacts, capabilities).Admit(selector)
            : null;
        return new(presentation, sections, outputSelector);
    }

    private static ReadOnlyCollection<DefinitionSection> AdmitSections(JsonElement declarations, HashSet<string> sectionIds,
        DefinitionNode root, SortedSet<string> capabilities)
    {
        var sections = new List<DefinitionSection>();
        foreach (JsonElement section in declarations.EnumerateArray())
        {
            Only(section, "id", "title", "description", "pointers", "detail", "applicableWhen", "groups");
            if (!sectionIds.Add(Text(section.GetProperty("id"), 64))) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            if (sectionIds.Count > 64) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
            PresentationText(section, root, capabilities);
            var paths = PresentationPaths(section.GetProperty("pointers"), root, nonempty: false);
            sections.Add(new(section, paths, AdmitGroups(section, paths, root, capabilities)));
        }
        if (sections.Count == 0) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
        return sections.AsReadOnly();
    }

    private static void ValidateJourneys(JsonElement presentation, HashSet<string> sectionIds,
        DefinitionNode root, SortedSet<string> capabilities)
    {
        var journeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement journey in presentation.GetProperty("journeys").EnumerateArray())
        {
            Only(journey, "id", "title", "description", "sections", "detail", "applicableWhen");
            if (!journeys.Add(Text(journey.GetProperty("id"), 64))) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            PresentationText(journey, root, capabilities);
            Strings(journey.GetProperty("sections"), maximum: 64, textMaximum: 64, nonempty: true);
            foreach (JsonElement section in journey.GetProperty("sections").EnumerateArray())
                if (!sectionIds.Contains(section.GetString()!)) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationReference);
        }
        if (journeys.Count is < 1 or > 16 || !journeys.Contains(presentation.GetProperty("defaultJourney").GetString()!))
            throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDefault);
    }

    private static ReadOnlyCollection<DefinitionSectionGroup> AdmitGroups(JsonElement section,
        ReadOnlyCollection<DefinitionPath> sectionPaths, DefinitionNode root, SortedSet<string> capabilities)
    {
        if (!section.TryGetProperty("groups", out JsonElement groups)) return ReadOnlyCollection<DefinitionSectionGroup>.Empty;
        if (groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() > 32)
            throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
        var groupIds = new HashSet<string>(StringComparer.Ordinal);
        var admitted = new List<DefinitionSectionGroup>(groups.GetArrayLength());
        foreach (JsonElement group in groups.EnumerateArray())
        {
            Only(group, "id", "title", "description", "pointers", "detail", "applicableWhen", "collapsed");
            if (!groupIds.Add(Text(group.GetProperty("id"), 64))) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            PresentationText(group, root, capabilities);
            if (group.TryGetProperty("collapsed", out JsonElement collapsed)) _ = collapsed.GetBoolean();
            var paths = PresentationPaths(group.GetProperty("pointers"), root, nonempty: true);
            foreach (DefinitionPath path in paths)
                if (!sectionPaths.Any(owner => owner.IsPrefixOf(path)))
                    throw new DefinitionException(DefinitionDiagnosticCodes.PresentationReference);
            admitted.Add(new(group, paths));
        }
        return admitted.AsReadOnly();
    }

    /// <summary>Validates shared title, description, disclosure and applicability of sections, groups and journeys.</summary>
    private static void PresentationText(JsonElement item, DefinitionNode root, SortedSet<string> capabilities)
    {
        Text(item.GetProperty("title"), 128);
        if (item.TryGetProperty("description", out var description)) Text(description, 2048);
        if (item.TryGetProperty("detail", out _)) Choice(item, "detail", "basic", "standard", "advanced");
        if (item.TryGetProperty("applicableWhen", out var condition)) ValidateCondition(condition, root, capabilities);
    }

    /// <summary>Admits unique root pointers that resolve through the schema, including nested object members.</summary>
    private static ReadOnlyCollection<DefinitionPath> PresentationPaths(JsonElement values, DefinitionNode root, bool nonempty)
    {
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > 1024 || nonempty && values.GetArrayLength() == 0)
            throw new DefinitionException(DefinitionDiagnosticCodes.PresentationLimit);
        var seen = new HashSet<DefinitionPath>();
        var paths = new List<DefinitionPath>(values.GetArrayLength());
        foreach (JsonElement pointer in values.EnumerateArray())
        {
            DefinitionPath path = DefinitionPath.Parse(pointer.GetString()!);
            if (!seen.Add(path)) throw new DefinitionException(DefinitionDiagnosticCodes.PresentationDuplicate);
            _ = ResolveReferencePath(root, path);
            paths.Add(path);
        }
        return paths.AsReadOnly();
    }

    private sealed class OutputSelectorAdmission(DefinitionNode root, JsonElement artifacts, SortedSet<string> capabilities)
    {
        internal DefinitionOutputSelector Admit(JsonElement selector)
        {
            Only(selector, "pointer", "options");
            DefinitionPath pointer = DefinitionPath.Parse(selector.GetProperty("pointer").GetString()!);
            if (!TryStableSelector(root, pointer, out DefinitionNode? field)
                || !field.Keywords.TryGetProperty("enum", out JsonElement enumeration))
                throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorField);
            var remaining = enumeration.EnumerateArray().Select(value => value.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            JsonElement options = selector.GetProperty("options");
            if (remaining.Count is < 1 or > 64 || options.GetArrayLength() is < 1 or > 64)
                throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorLimit);
            var optionValues = options.EnumerateArray().Select(option => option.GetProperty("value").GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            int optionIndex = 0;
            foreach (JsonElement option in options.EnumerateArray())
            {
                string value = ValidateOption(option, remaining);
                if (option.TryGetProperty("nextActions", out var actions))
                    ValidateActions(actions, optionValues, value, optionIndex);
                ValidateArtifacts(option, pointer, value);
                optionIndex++;
            }
            if (remaining.Count != 0) throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorValue);
            return new(selector, pointer);
        }

        private static string ValidateOption(JsonElement option, HashSet<string> remaining)
        {
            Only(option, "value", "title", "description", "artifactIds", "nextActions");
            string value = option.GetProperty("value").GetString()!;
            if (!remaining.Remove(value)) throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorValue);
            Text(option.GetProperty("title"), 128);
            if (option.TryGetProperty("description", out var description)) Text(description, 2048);
            return value;
        }

        private void ValidateActions(JsonElement actions, HashSet<string> optionValues, string value, int optionIndex)
        {
            if (actions.GetArrayLength() > 63) throw new DefinitionException(DefinitionDiagnosticCodes.NextActionLimit);
            if (actions.GetArrayLength() > 0) capabilities.Add("presentation.next-actions");
            var targets = new HashSet<string>(StringComparer.Ordinal);
            int actionIndex = 0;
            foreach (JsonElement action in actions.EnumerateArray())
            {
                try
                {
                    ValidateAction(action, optionValues: optionValues, targets: targets, value);
                }
                catch (DefinitionException exception)
                {
                    throw exception.AtSchemaPath("/presentation/outputSelector/options/"
                        + optionIndex.ToString(CultureInfo.InvariantCulture) + "/nextActions/"
                        + actionIndex.ToString(CultureInfo.InvariantCulture));
                }
                actionIndex++;
            }
        }

        private void ValidateAction(JsonElement action, HashSet<string> optionValues, HashSet<string> targets, string value)
        {
            Only(action, "targetOption", "title", "description", "proposedWhen", "priority");
            string target = action.GetProperty("targetOption").GetString()!;
            if (!optionValues.Contains(target) || target == value)
                throw new DefinitionException(DefinitionDiagnosticCodes.NextActionTarget);
            if (!targets.Add(target)) throw new DefinitionException(DefinitionDiagnosticCodes.NextActionDuplicate);
            Text(action.GetProperty("title"), 128);
            if (action.TryGetProperty("description", out var actionDescription)) Text(actionDescription, 2048);
            if (action.TryGetProperty("priority", out _)) Choice(action, "priority", "recommended", "available", "optional");
            if (action.TryGetProperty("proposedWhen", out var condition)) ValidateCondition(condition, root, capabilities);
        }

        private void ValidateArtifacts(JsonElement option, DefinitionPath pointer, string value)
        {
            JsonElement artifactIds = option.GetProperty("artifactIds");
            Strings(artifactIds, maximum: 64, textMaximum: 128, nonempty: true);
            foreach (JsonElement id in artifactIds.EnumerateArray())
            {
                JsonElement artifact = artifacts.EnumerateArray().FirstOrDefault(
                    artifact => artifact.GetProperty("id").GetString() == id.GetString());
                if (artifact.ValueKind == JsonValueKind.Undefined
                    || !artifact.GetProperty("projection").TryGetProperty("when", out JsonElement guard)
                    || guard.GetProperty("op").GetString() != "equals"
                    || guard.GetProperty("reference").GetProperty("scope").GetString() != "root"
                    || guard.GetProperty("reference").GetProperty("path").GetString() != pointer.ToPointer()
                    || guard.GetProperty("value").ValueKind != JsonValueKind.String
                    || guard.GetProperty("value").GetString() != value)
                    throw new DefinitionException(DefinitionDiagnosticCodes.OutputSelectorArtifact);
            }
        }
    }

    internal static void ValidateLocalization(JsonElement document)
    {
        var locales = new SortedSet<string>(StringComparer.Ordinal) { "en" };
        if (document.TryGetProperty("localization", out var localization))
        {
            Only(localization, "defaultLocale", "translations");
            locales.Clear();
            locales.Add(Text(localization.GetProperty("defaultLocale"), 128));
            foreach (JsonProperty translation in localization.GetProperty("translations").EnumerateObject())
            {
                Text(JsonSerializer.SerializeToElement(translation.Name, CoreJsonContext.Default.String), 128);
                locales.Add(translation.Name);
                Only(translation.Value, "direction", "overrides");
                if (translation.Value.TryGetProperty("direction", out _)) Choice(translation.Value, "direction", "ltr", "rtl");
                if (translation.Value.TryGetProperty("overrides", out var overrides))
                    foreach (JsonProperty entry in overrides.EnumerateObject())
                        ValidateOverride(document, entry);
            }
        }
        if (!document.GetProperty("locales").EnumerateArray().Select(value => value.GetString()).SequenceEqual(locales, StringComparer.Ordinal))
            throw new DefinitionException(DefinitionDiagnosticCodes.LocalesInvalid);
    }

    private static void ValidateOverride(JsonElement document, JsonProperty entry)
    {
        IReadOnlyList<string> segments = DefinitionPath.Parse(entry.Name).Segments;
        if (segments.Count == 0 || segments[^1] is not ("title" or "description" or "instructions"
            or "label" or "explanation" or "units" or "placeholder" or "defaultText" or "deprecationMessage"
            or "message")
            && !(segments[^1] is "true" or "false" && segments.Count > 1 && segments[^2] == "booleanLabels"))
            throw new DefinitionException(DefinitionDiagnosticCodes.LocalizationTarget);
        if (ResolveOverride(document, segments).ValueKind != JsonValueKind.String)
            throw new DefinitionException(DefinitionDiagnosticCodes.LocalizationTarget);
        Text(entry.Value, 4096);
    }

    private static JsonElement ResolveOverride(JsonElement target, IReadOnlyList<string> segments)
    {
        foreach (string segment in segments)
        {
            if (target.ValueKind == JsonValueKind.Object && target.TryGetProperty(segment, out var child)) target = child;
            else if (target.ValueKind == JsonValueKind.Array
                && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                && index >= 0 && index < target.GetArrayLength()
                && segment == index.ToString(CultureInfo.InvariantCulture)) target = target[index];
            else throw new DefinitionException(DefinitionDiagnosticCodes.LocalizationTarget);
        }
        return target;
    }
}
