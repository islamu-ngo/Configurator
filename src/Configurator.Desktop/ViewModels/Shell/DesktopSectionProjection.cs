namespace Configurator.Desktop.ViewModels.Shell;

using Configurator.Core.Definitions;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Presentation;

/// <summary>Reuses section and group controls within a form while refreshing field visibility and progress.</summary>
internal sealed class DesktopSectionProjection(FormWorkspaceViewModel workspace, Func<DefinitionFormModel?> currentForm)
{
    internal DesktopSectionViewModel[] Build(DefinitionFormModel? form, DesktopSectionViewModel[] previous)
    {
        if (form is null) return [];
        if (workspace.Fields.Any(field => field is RootFieldViewModel))
            return [Section(previous, form, id: "root", title: workspace.Strings["Configure"], description: null,
                workspace.Fields, form.Projection.Progress, status: null, rawGroups: null)];
        return form.Projection.Sections.Select(section => Section(previous, form,
            id: section.Id, title: section.Title, description: section.Description,
            Array.AsReadOnly(workspace.Fields.Where(field => section.Fields.Contains(field.Id) && field.IsVisible).ToArray()),
            form.Projection.SectionProgress.GetValueOrDefault(section.Id) ?? DefinitionFormProgress.Empty,
            form.Projection.SectionStatuses.GetValueOrDefault(section.Id),
            section.Groups)).ToArray();
    }

    private DesktopSectionViewModel Section(DesktopSectionViewModel[] previous, DefinitionFormModel form,
        string id,
        string title,
        string? description,
        IReadOnlyList<FieldViewModel> fields,
        DefinitionFormProgress progress,
        SectionStatusProjection? status,
        IReadOnlyList<DefinitionFormSectionGroup>? rawGroups)
    {
        DesktopSectionViewModel? existing = previous.FirstOrDefault(section => section.Id == id);
        DesktopSectionGroupViewModel[] groups = BuildGroups(existing?.Groups, id, rawGroups, fields);
        SectionConfigurationStatus configStatus = StatusOf(status);
        SectionReviewCoverage coverage = status?.Coverage ?? SectionReviewCoverage.NotVisited;
        bool newlyRelevant = status?.HasNewlyRelevantSettings == true;
        int hiddenOpt = status?.AvailableOptionalCount ?? 0;
        if (existing is null)
        {
            string capturedId = id;
            existing = new(id: id, title: title, description: description, fields, progress, configStatus, coverage, newlyRelevant, hiddenOpt, groups, workspace.Strings,
                reviewed => currentForm()?.SetSectionReviewed(capturedId, reviewed));
        }
        else existing.Refresh(title: title, description: description, fields, progress, configStatus, coverage, newlyRelevant, hiddenOpt, groups, workspace.Strings);
        existing.IsChanged = id == "root"
            ? form.HasWorkspaceChanges
            : form.Projection.ChangedSectionIds.Contains(id);
        return existing;
    }

    private static SectionConfigurationStatus StatusOf(SectionStatusProjection? status) =>
        status?.ConfigurationStatus ?? SectionConfigurationStatus.OptionalUnset;

    private DesktopSectionGroupViewModel[] BuildGroups(
        IReadOnlyList<DesktopSectionGroupViewModel>? existingGroups,
        string sectionId,
        IReadOnlyList<DefinitionFormSectionGroup>? rawGroups,
        IReadOnlyList<FieldViewModel> sectionFields)
    {
        if (rawGroups is null || rawGroups.Count == 0) return [];
        var list = new List<DesktopSectionGroupViewModel>(rawGroups.Count);
        foreach (DefinitionFormSectionGroup raw in rawGroups)
        {
            if (!raw.IsApplicable) continue;
            FieldViewModel[] groupFields = sectionFields
                .Where(field => raw.Fields.Contains(field.Id, StringComparer.Ordinal))
                .ToArray();
            DesktopSectionGroupViewModel? existing = existingGroups?
                .FirstOrDefault(item => string.Equals(a: item.Id, b: raw.Id, StringComparison.Ordinal));
            if (existing is null)
            {
                string groupId = raw.Id;
                list.Add(new DesktopSectionGroupViewModel(
                    raw,
                    groupFields,
                    expanded => currentForm()?.SetGroupExpanded(sectionId: sectionId, groupId: groupId, expanded)));
            }
            else
            {
                existing.Refresh(raw, groupFields);
                list.Add(existing);
            }
        }
        return list.ToArray();
    }
}
