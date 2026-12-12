namespace Configurator.Presentation;

using System.Globalization;
using Configurator.Core.Definitions;

/// <summary>Owns the admitted display layout, its localization, and the derived discovery caches under the form gate.</summary>
internal sealed class DefinitionFormDisplay
{
    private readonly DefinitionLocalization _localization;
    private readonly Dictionary<string, int> _sectionPositions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _experiencePositions = new(StringComparer.Ordinal);
    private IReadOnlyList<DefinitionFormSection>? _displaySections;
    private IReadOnlyList<DefinitionFormExperience>? _displayExperiences;
    private Lazy<IReadOnlyList<DefinitionDiscoveryEntry>>? _orderedEntries;
    private Lazy<IReadOnlyList<DefinitionDiscoveryEntry>>? _relevantEntries;
    private Lazy<DefinitionDiscoverySnapshot>? _discovery;

    internal DefinitionFormDisplay(PreparationDefinition definition)
    {
        _localization = definition.Localization;
        var assigned = new HashSet<DefinitionFieldId>();
        var assignedPaths = new HashSet<DefinitionPath>();
        var sections = new List<DefinitionFormSection>();
        if (definition.Presentation is { } authored)
        {
            foreach (DefinitionSection section in authored.Sections)
            {
                _sectionPositions.TryAdd(section.Id, sections.Count);
                DefinitionPath[] ownedPaths = section.Paths.Where(assignedPaths.Add).ToArray();
                IReadOnlyList<DefinitionFieldId> sectionFields = ownedPaths.Length == section.Paths.Count
                    ? section.Fields : SectionFieldIds(ownedPaths);
                assigned.UnionWith(sectionFields);
                DefinitionFormSectionGroup[] groups = ProjectGroups(section);
                sections.Add(new(id: section.Id, title: section.Title, description: section.Description,
                    sectionFields, section.Disclosure, ownedPaths, groups));
            }
            for (int i = 0; i < authored.Experiences.Count; i++)
                _experiencePositions.TryAdd(authored.Experiences[i].Id, i);
        }

        FieldDefinition[] unlisted = definition.Fields.Where(field => !assigned.Contains(field.Id)).ToArray();
        string? fallback = null;
        if (unlisted.Length > 0 || sections.Count == 0)
        {
            fallback = "configure";
            for (int suffix = 1; sections.Any(section => section.Id == fallback); suffix++)
                fallback = "configure-" + suffix.ToString(CultureInfo.InvariantCulture);
            sections.Add(new(id: fallback, title: "Configure", description: null,
                fields: unlisted.Select(field => field.Id),
                paths: unlisted.Select(field => DefinitionPath.FromSegments([field.Name]))));
        }
        Sections = Array.AsReadOnly(sections.ToArray());
        Experiences = Array.AsReadOnly(definition.Presentation is { } presentation
            ? presentation.Experiences.Select(experience => new DefinitionFormExperience(id: experience.Id,
                title: experience.Title, experience.InitialDisclosure, experience.Navigation,
                fallback is null ? experience.Sections : experience.Sections.Append(fallback),
                experience.Description)).ToArray()
            : [new DefinitionFormExperience(id: "configure", title: "Configure", FieldDisclosure.Guided,
                "sections", Sections.Select(section => section.Id), null)]);
    }

    internal IReadOnlyList<DefinitionFormSection> Sections { get; }
    internal IReadOnlyList<DefinitionFormExperience> Experiences { get; }

    private static DefinitionFormSectionGroup[] ProjectGroups(DefinitionSection section) =>
        section.Groups.Select(group => new DefinitionFormSectionGroup
        {
            Id = group.Id,
            Title = group.Title,
            Description = group.Description,
            Disclosure = group.Disclosure,
            InitiallyCollapsed = group.InitiallyCollapsed,
            IsApplicable = true,
            HasBlockingIssue = false,
            IsExpanded = !group.InitiallyCollapsed,
            Paths = group.Paths,
            Fields = Array.AsReadOnly(SectionFieldIds(group.Paths).Select(id => id.ToString()).ToArray())
        }).ToArray();

    internal IReadOnlyList<DefinitionFormSection> LocalizedSections(string locale)
    {
        if (_displaySections is not null) return _displaySections;
        var result = new DefinitionFormSection[Sections.Count];
        for (int s = 0; s < Sections.Count; s++)
        {
            DefinitionFormSection section = Sections[s];
            if (!_sectionPositions.TryGetValue(section.Id, out int index))
            {
                result[s] = new DefinitionFormSection(id: section.Id, title: PresentationStrings.Get(key: "Configure", locale: locale),
                    description: section.Description, section.FieldIds, section.Disclosure, section.Paths, section.Groups, section.IsApplicable);
                continue;
            }
            string prefix = "/presentation/sections/" + index.ToString(CultureInfo.InvariantCulture);
            var groups = new DefinitionFormSectionGroup[section.Groups.Count];
            for (int g = 0; g < groups.Length; g++)
            {
                DefinitionFormSectionGroup group = section.Groups[g];
                string groupPrefix = prefix + "/groups/" + g.ToString(CultureInfo.InvariantCulture);
                groups[g] = group with
                {
                    Title = _localization.Text(locale: locale, schemaPath: groupPrefix + "/title", baseText: group.Title)!,
                    Description = _localization.Text(locale: locale, schemaPath: groupPrefix + "/description", baseText: group.Description)
                };
            }
            result[s] = new DefinitionFormSection(section.Id,
                _localization.Text(locale: locale, schemaPath: prefix + "/title", baseText: section.Title)!,
                _localization.Text(locale: locale, schemaPath: prefix + "/description", baseText: section.Description),
                section.FieldIds, section.Disclosure, section.Paths, groups, section.IsApplicable);
        }
        return _displaySections = Array.AsReadOnly(result);
    }

    internal IReadOnlyList<DefinitionFormExperience> LocalizedExperiences(string locale)
    {
        if (_displayExperiences is not null) return _displayExperiences;
        var result = new DefinitionFormExperience[Experiences.Count];
        for (int e = 0; e < Experiences.Count; e++)
        {
            DefinitionFormExperience experience = Experiences[e];
            if (!_experiencePositions.TryGetValue(experience.Id, out int index))
            {
                result[e] = new DefinitionFormExperience(id: experience.Id, title: PresentationStrings.Get(key: "Configure", locale: locale),
                    experience.InitialDisclosure, experience.Navigation, experience.Sections, experience.Description);
                continue;
            }
            string prefix = "/presentation/journeys/" + index.ToString(CultureInfo.InvariantCulture);
            result[e] = new DefinitionFormExperience(experience.Id,
                _localization.Text(locale: locale, schemaPath: prefix + "/title", baseText: experience.Title)!, experience.InitialDisclosure,
                experience.Navigation, experience.Sections, _localization.Text(locale: locale, schemaPath: prefix + "/description", baseText: experience.Description));
        }
        return _displayExperiences = Array.AsReadOnly(result);
    }

    internal IReadOnlyList<DefinitionFormSection> OrderedSections(DefinitionFormIndex index, DefinitionViewState view)
    {
        IReadOnlyList<DefinitionFormSection> sections = LocalizedSections(view.Locale);
        if (view.EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous) return sections;
        var byId = sections.ToDictionary(section => section.Id, StringComparer.Ordinal);
        return Array.AsReadOnly(index.ExperienceSections[view.SelectedExperienceId]
            .Select(section => byId[section.Id]).ToArray());
    }

    internal Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> OrderedEntries(
        DefinitionFormFacts facts, DefinitionFormIndex index, DefinitionViewState view) =>
        _orderedEntries ??= OrderEntries(facts.Entries, OrderedSections(index, view), _localization, view.Locale);

    internal Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> RelevantEntries(
        DefinitionFormFacts facts, DefinitionFormIndex index, DefinitionViewState view) =>
        _relevantEntries ??= SelectRelevantEntries(OrderedEntries(facts, index, view), facts.RelevantPaths, index);

    internal Lazy<DefinitionDiscoverySnapshot> Discovery(
        DefinitionFormFacts facts, DefinitionFormIndex index, DefinitionViewState view) =>
        _discovery ??= Search(OrderedEntries(facts, index, view), view.DiscoverySelection);

    internal void InvalidateLocalizedLayout()
    {
        _displaySections = null;
        _displayExperiences = null;
        InvalidateEntries();
    }

    internal void InvalidateEntries()
    {
        _orderedEntries = null;
        _relevantEntries = null;
        InvalidateSearch();
    }

    internal void InvalidateSearch() => _discovery = null;

    private static DefinitionFieldId[] SectionFieldIds(IReadOnlyList<DefinitionPath> paths) =>
        paths.Where(path => path.Segments.Count > 0)
            .Select(path => DefinitionProfile.FieldId(path.Segments[0]))
            .Distinct()
            .ToArray();

    // Published projections can evaluate these after the form changes or retires.
    // Capture only generation-specific inputs, never the mutable view or editing owner.
    private static Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> OrderEntries(
        Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> entries, IReadOnlyList<DefinitionFormSection> sections,
        DefinitionLocalization localization, string locale)
    {
        var order = sections.Select((section, position) => (section.Id, position))
            .ToDictionary(item => item.Id, item => item.position, StringComparer.Ordinal);
        return new(() => Array.AsReadOnly(entries.Value
            .Select(entry => entry.WithDisplay(localization, locale: locale,
                sectionTitle: sections[order[entry.SectionId]].Title, order[entry.SectionId])).ToArray()));
    }

    private static Lazy<DefinitionDiscoverySnapshot> Search(
        Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> entries, DefinitionDiscoverySelection selection) =>
        new(() => DefinitionDiscovery.Search(entries.Value, selection));

    private static Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> SelectRelevantEntries(
        Lazy<IReadOnlyList<DefinitionDiscoveryEntry>> entries, Lazy<IReadOnlySet<DefinitionPath>> paths,
        DefinitionFormIndex index) =>
        new(() =>
        {
            IReadOnlyList<DefinitionDiscoveryEntry> all = entries.Value;
            IReadOnlySet<DefinitionPath> relevant = paths.Value;
            if (relevant.Count == 0) return Array.Empty<DefinitionDiscoveryEntry>();
            var selected = new List<DefinitionDiscoveryEntry>(Math.Min(val1: all.Count, val2: relevant.Count));
            foreach (DefinitionDiscoveryEntry entry in all)
            {
                DefinitionPath key = entry.RelativePath.Count == 0
                    ? index.PathKey(index.RootPath(entry.FieldId))
                    : index.PathKey([entry.FieldId, .. entry.RelativePath]);
                if (relevant.Contains(key))
                    selected.Add(entry);
            }
            return Array.AsReadOnly(selected.ToArray());
        });
}
