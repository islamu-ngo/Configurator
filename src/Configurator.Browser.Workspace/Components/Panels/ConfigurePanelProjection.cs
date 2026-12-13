namespace Configurator.Browser.Components.Panels;

using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Derives section visibility from one form projection and caches discovery matches for that projection only.</summary>
internal sealed class ConfigurePanelProjection
{
    private DefinitionFormProjection? _cachedMatchProjection;
    private HashSet<string>? _cachedMatchedFieldIds;

    internal static string? RootOutputField(DefinitionFormModel form) =>
        form.Definition.Presentation?.OutputSelector?.Location.Segments is [var name]
            ? DefinitionProfile.FieldId(name).ToString() : null;

    internal static DefinitionFormSection[] ResolveVisibleSections(
        DefinitionFormModel form,
        IReadOnlyList<DefinitionFormSection> sections) =>
        ResolveVisibleSectionsWithStates(form, sections).Sections;

    internal static (IReadOnlyDictionary<string, FieldState> States, DefinitionFormSection[] Sections) ResolveVisibleSectionsWithStates(
        DefinitionFormModel form,
        IReadOnlyList<DefinitionFormSection> sections)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(sections);

        bool allSections = form.ConfigureLayoutMode == ConfigureLayoutMode.AllSections;
        DefinitionFormExperience experience = form.DisplayExperiences.Single(item => item.Id == form.SelectedExperienceId);
        DefinitionFormProjection projection = form.Projection;
        IReadOnlyDictionary<string, FieldState> states = projection.FieldStatesById;
        string? outputField = RootOutputField(form);

        DefinitionFormSection[] visible = sections.Where(section =>
            allSections
                ? section.IsApplicable &&
                  projection.SectionStatuses.GetValueOrDefault(section.Id)?.ConfigurationStatus != SectionConfigurationStatus.OutsideSelectedScope &&
                  section.Fields.Any(fieldId => fieldId != outputField && states[fieldId].IsActive && projection.IsFieldVisible(fieldId))
                : (experience.Sections.Contains(section.Id)
                  || section.Fields.Any(fieldId => fieldId != outputField && states[fieldId].IsActive && projection.IsFieldVisible(fieldId))))
            .ToArray();

        return (states, visible);
    }

    internal HashSet<string> GetMatchedFieldIds(DefinitionFormProjection projection)
    {
        if (!ReferenceEquals(objA: _cachedMatchProjection, objB: projection) || _cachedMatchedFieldIds is null)
        {
            _cachedMatchProjection = projection;
            _cachedMatchedFieldIds = projection.Matches
                .Select(match => match.Entry.FieldId)
                .ToHashSet(StringComparer.Ordinal);
        }
        return _cachedMatchedFieldIds;
    }
}
