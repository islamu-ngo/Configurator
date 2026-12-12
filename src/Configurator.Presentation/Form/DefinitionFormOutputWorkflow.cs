namespace Configurator.Presentation;

using System.Globalization;
using System.Text.Json;
using Configurator.Core.Definitions;

public sealed partial class DefinitionFormModel
{

    /// <summary>Captures the complete eligible set from an adapter's successful preparation.</summary>
    public DefinitionOutputExportContext CaptureOutputExportContext(long preparedInputRevision, IEnumerable<string> eligibleArtifactIds) =>
        _lifetime.OutputCommands.CaptureOutputExportContext(preparedInputRevision, eligibleArtifactIds);

    /// <summary>Records acknowledged actions only while their prepared authority remains current.</summary>
    public bool RecordOutputExport(DefinitionOutputExportContext context, IEnumerable<string> successfulArtifactIds,
        DefinitionOutputDeliveryKind deliveryKind) => _lifetime.OutputCommands.RecordOutputExport(context, successfulArtifactIds, deliveryKind);

    /// <summary>Retires preparation authority while retaining already acknowledged physical actions.</summary>
    public void InvalidateOutputExports() => _lifetime.OutputCommands.InvalidateOutputExports();
    public WorkspaceOutputWorkflow OutputWorkflow => _lifetime.OutputCommands.OutputWorkflow;

    private sealed class OutputCommands(FormLifetime lifetime)
    {
        private readonly object _outputWorkflowOwner = new();
        private long _outputExportGeneration;
        private DefinitionOutputExportContext? _outputExportContext;
        private readonly List<(DefinitionOutputExportContext Context, List<DefinitionOutputDelivery> Deliveries)> _outputExports = [];

        internal DefinitionOutputExportContext CaptureOutputExportContext(long preparedInputRevision,
            IEnumerable<string> eligibleArtifactIds)
        {
            ArgumentNullException.ThrowIfNull(eligibleArtifactIds);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (preparedInputRevision != lifetime.Form.InputRevision)
                throw new InvalidOperationException("export-context-stale");
            string[] artifacts = eligibleArtifactIds.Take(lifetime.Form.Definition.Artifacts.Count + 1).ToArray();
            string[] eligible = lifetime.Form.EligibleArtifacts.Select(artifact => artifact.Id).ToArray();
            if (artifacts.Length == 0 || artifacts.Length != artifacts.Distinct(StringComparer.Ordinal).Count()
                || !artifacts.ToHashSet(StringComparer.Ordinal).SetEquals(eligible))
                throw new ArgumentException(message: "export-artifacts-invalid", paramName: nameof(eligibleArtifactIds));
            _outputExportGeneration = checked(_outputExportGeneration + 1);
            return _outputExportContext = new(_outputWorkflowOwner, _outputExportGeneration,
                SelectedOutputOption(), preparedInputRevision, artifacts);
        }

        internal bool RecordOutputExport(DefinitionOutputExportContext context,
            IEnumerable<string> successfulArtifactIds, DefinitionOutputDeliveryKind deliveryKind)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(successfulArtifactIds);
            using var mutation = lifetime.Form.BeginMutation();
            if (lifetime.Disposed || !Enum.IsDefined(deliveryKind) || !IsCurrentExport(context)) return false;
            string[] successes = successfulArtifactIds.Take(context.ArtifactIds.Count + 1).ToArray();
            if (successes.Length == 0 || successes.Length != successes.Distinct(StringComparer.Ordinal).Count()
                || successes.Any(id => !context.ArtifactIds.Contains(id, StringComparer.Ordinal)))
                return false;
            List<DefinitionOutputDelivery> deliveries = CurrentDeliveries(context);
            foreach (string id in successes)
            {
                var delivery = new DefinitionOutputDelivery(id, deliveryKind);
                if (!deliveries.Contains(delivery)) deliveries.Add(delivery);
            }
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.OutputWorkflow));
            return true;
        }

        private bool IsCurrentExport(DefinitionOutputExportContext context) =>
            ReferenceEquals(objA: context.Owner, objB: _outputWorkflowOwner)
            && ReferenceEquals(objA: context, objB: _outputExportContext) && context.Generation == _outputExportGeneration
            && context.InputRevision == lifetime.Form.InputRevision && context.Option == SelectedOutputOption();

        private List<DefinitionOutputDelivery> CurrentDeliveries(DefinitionOutputExportContext context)
        {
            int index = _outputExports.FindIndex(item => item.Context.Option == context.Option);
            if (index >= 0 && _outputExports[index].Context.InputRevision == context.InputRevision
                && _outputExports[index].Context.ArtifactIds.ToHashSet(StringComparer.Ordinal).SetEquals(context.ArtifactIds))
                return _outputExports[index].Deliveries;
            var deliveries = new List<DefinitionOutputDelivery>();
            if (index >= 0) _outputExports.RemoveAt(index);
            _outputExports.Add((context, deliveries));
            return deliveries;
        }

        internal void InvalidateOutputExports()
        {
            using var mutation = lifetime.Form.BeginMutation();
            RetireOutputWorkflow(clearHistory: false);
        }

        internal void RetireOutputWorkflow(bool clearHistory)
        {
            _outputExportContext = null;
            _outputExportGeneration = checked(_outputExportGeneration + 1);
            if (clearHistory) _outputExports.Clear();
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.OutputWorkflow));
        }

        private string? SelectedOutputOption() =>
            lifetime.Form.Definition.Presentation?.OutputSelector is { } selector
            && lifetime.Form.Validate().TryGetEffectiveValue(selector.Location, out JsonElement selected)
            && selected.ValueKind == JsonValueKind.String ? selected.GetString() : null;

        internal WorkspaceOutputWorkflow OutputWorkflow
        {
            get
            {
                lock (lifetime.Gate)
                {
                    if (lifetime.Disposed) return new([], []);
                    DefinitionOutputSelector? selector = lifetime.Form.Definition.Presentation?.OutputSelector;
                    List<DefinitionOutputTaskState> tasks = OutputTasks(selector);
                    string? selected = SelectedOutputOption();
                    var proposals = new List<DefinitionOutputNextActionState>();
                    if (selector is { Options.Count: > 1 }
                        && tasks.Any(task => task.Option == selected
                            && task.Status is DefinitionOutputExportStatus.Partial or DefinitionOutputExportStatus.ExportedCurrent))
                        AddNextActions(selector, selected, tasks, proposals);
                    return new(tasks.AsReadOnly(), proposals.AsReadOnly());
                }
            }
        }

        private List<DefinitionOutputTaskState> OutputTasks(DefinitionOutputSelector? selector)
        {
            var tasks = new List<DefinitionOutputTaskState>();
            foreach (var receipt in _outputExports)
            {
                bool stale = receipt.Context.InputRevision != lifetime.Form.InputRevision;
                bool complete = receipt.Context.ArtifactIds.All(id =>
                    receipt.Deliveries.Any(delivery => delivery.ArtifactId == id));
                tasks.Add(new(receipt.Context.Option,
                    stale ? DefinitionOutputExportStatus.ExportedStale : complete
                        ? DefinitionOutputExportStatus.ExportedCurrent : DefinitionOutputExportStatus.Partial,
                    Array.AsReadOnly(receipt.Context.ArtifactIds.ToArray()),
                    Array.AsReadOnly(receipt.Deliveries.ToArray())));
            }

            foreach (DefinitionOutputOption option in selector?.Options ?? [])
                if (!tasks.Any(task => task.Option == option.Value))
                    tasks.Add(new(option.Value, DefinitionOutputExportStatus.NotExported,
                        option.ArtifactIds, []));
            return tasks;
        }

        private void AddNextActions(DefinitionOutputSelector selector, string? selected,
            List<DefinitionOutputTaskState> tasks, List<DefinitionOutputNextActionState> proposals)
        {
            int optionIndex = selector.Options.ToList().FindIndex(option => option.Value == selected);
            DefinitionOutputOption? option = optionIndex < 0 ? null : selector.Options[optionIndex];
            foreach (var item in (option?.NextActions ?? []).Select((action, index) => (Action: action, Index: index))
                .OrderBy(item => item.Action.Priority switch { "recommended" => 0, "optional" => 2, _ => 1 }))
            {
                DefinitionOutputNextAction action = item.Action;
                if (action.EvaluateProposal(lifetime.Form.Validate()) != true
                    || tasks.Any(task => task.Option == action.TargetOption
                        && task.Status == DefinitionOutputExportStatus.ExportedCurrent))
                    continue;
                string prefix = "/presentation/outputSelector/options/" + optionIndex.ToString(CultureInfo.InvariantCulture)
                    + "/nextActions/" + item.Index.ToString(CultureInfo.InvariantCulture);
                proposals.Add(new(action.TargetOption,
                    lifetime.Localization.Text(locale: lifetime.Form.Locale, schemaPath: prefix + "/title", baseText: action.Title)!,
                    Description: lifetime.Localization.Text(locale: lifetime.Form.Locale, schemaPath: prefix + "/description", baseText: action.Description), Priority: action.Priority));
            }
        }
    }
}
