namespace Configurator.Presentation;

using Configurator.Core.Definitions;

/// <summary>Applies the same disclosure precedence to root projections and individual editor queries.</summary>
internal sealed class DefinitionEditorVisibility(DefinitionFormModel form, DefinitionFormIndex index, DefinitionViewState view)
{
    internal bool IsSelector(DefinitionPath path) =>
        path.Segments.Count == 1 && form.Definition.Deployment is not null &&
        index.FieldIdsByName.TryGetValue(path.Segments[0], out DefinitionFieldId? fieldId) &&
        form.IsConfigurationSelectorRoot(fieldId, form.Facts.Validation);

    internal bool IsRootVisible(DefinitionFieldId fieldId, DefinitionFormFacts facts, DefinitionFormExperience experience,
        IReadOnlyDictionary<string, SectionStatusProjection> statuses)
    {
        if (form.Definition.Deployment is not null && form.IsConfigurationSelectorRoot(fieldId, facts.Validation))
            return false;
        if (!index.TryGetRootDataPath(fieldId, out DefinitionPath? path) ||
            !index.Roots.TryGetValue(fieldId, out DefinitionFormIndex.Node? node))
            return false;
        if (!IsRelevant(path, facts)) return false;

        DefinitionFormSection? section = index.SectionsByField.GetValueOrDefault(fieldId) ?? index.ResolveSection(path);
        if (view.EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous)
        {
            if (!SectionApplicable(section, statuses)) return false;
            return IsContinuousVisible(path, facts, view.IsSectionExpanded(section), index.RootIdentities[fieldId]);
        }
        return IsAuthoredVisible(path, node, facts, section, experience, index.RootIdentities[fieldId]);
    }

    private static bool IsRelevant(DefinitionPath path, DefinitionFormFacts facts) =>
        (facts.Validation.ConfigurationContext is not { } context || context.RelevantLocations.Contains(path))
        && facts.EditorState(path) is not { IsActive: false };

    private static bool SectionApplicable(DefinitionFormSection? section, IReadOnlyDictionary<string, SectionStatusProjection> statuses) =>
        section is null || !statuses.TryGetValue(section.Id, out SectionStatusProjection? status) || status.IsApplicable;

    internal bool IsActivePathVisible(DefinitionPath path, DefinitionFormIndex.Node node, DefinitionFormFacts facts)
    {
        DefinitionFormSection? section = path.Segments.Count > 0 ? index.ResolveSection(path) : null;
        if (view.EditorVisibility == DefinitionEditorVisibilityPolicy.Continuous)
        {
            if (section is not null && index.AuthoredSectionsById.TryGetValue(section.Id, out DefinitionSection? authored) &&
                !authored.IsApplicable(facts.Validation))
                return false;
            return IsContinuousVisible(path, facts, view.IsSectionExpanded(section));
        }
        return IsAuthoredVisible(path, node, facts, section);
    }

    internal bool IsContinuousVisible(DefinitionPath path, DefinitionFormFacts facts, bool sectionExpanded,
        string? rootIdentity = null)
    {
        if (RequiresDisclosure(path, facts) || IsPromoted(path, rootIdentity)) return true;
        return TryLocalExpansion(path, out bool expanded) ? expanded : sectionExpanded;
    }

    private bool IsAuthoredVisible(DefinitionPath path, DefinitionFormIndex.Node node, DefinitionFormFacts facts,
        DefinitionFormSection? section, DefinitionFormExperience? experience = null, string? rootIdentity = null)
    {
        if (RequiresDisclosure(path, facts) || node.HasEssentialDecision || IsPromoted(path, rootIdentity)) return true;
        if (TryLocalExpansion(path, out bool expanded)) return expanded;
        experience ??= form.Experiences.Single(item => item.Id == view.SelectedExperienceId);
        if (section is not null && !experience.Sections.Contains(section.Id)) return false;
        if (view.EditorVisibility == DefinitionEditorVisibilityPolicy.Direct && form.CanEdit(path)) return true;
        return view.ShowsAuthoredDetail(section, node.Disclosure, experience);
    }

    private static bool RequiresDisclosure(DefinitionPath path, DefinitionFormFacts facts) =>
        facts.NeedsCorrection(path) || facts.HasRequiredDescendant(path);

    private bool IsPromoted(DefinitionPath path, string? rootIdentity) =>
        view.PromotedPaths.Count > 0 && view.PromotedPaths.Contains(rootIdentity ?? form.GetEditorIdentity(path));

    internal bool TryLocalExpansion(DefinitionPath path, out bool expanded)
    {
        if (view.EditorExpansion.Count > 0)
        {
            for (int length = path.Segments.Count; length >= 0; length--)
            {
                DefinitionPath prefix = DefinitionPath.FromSegments(path.Segments.Take(length));
                if (view.EditorExpansion.TryGetValue(form.GetEditorIdentity(prefix), out expanded))
                    return true;
            }
        }
        expanded = false;
        return false;
    }

    internal bool AreContinuousPathsAlwaysVisible(DefinitionFormSection section)
    {
        if (form.Definition.Deployment is not null || view.EditorExpansion.Count > 0 || index.Root.HasVariants)
            return false;
        foreach (DefinitionFieldId fieldId in section.FieldIds)
        {
            if (!index.Roots.TryGetValue(fieldId, out DefinitionFormIndex.Node? root) ||
                root.Schema.Type is DefinitionNodeType.Mapping or DefinitionNodeType.Sequence ||
                root.Schema.Variants.Count > 0)
                return false;
        }
        return true;
    }
}
