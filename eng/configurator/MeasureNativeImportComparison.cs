namespace Configurator.Engineering;

#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
using System.ComponentModel;
#endif
using System.Diagnostics;
using System.Text.Json;
using Configurator.Core;
using Configurator.Presentation;
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
using Avalonia.Controls;
using Avalonia.Threading;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;
#else
using Configurator.Terminal.Views.Windows;
using global::Terminal.Gui.App;
using global::Terminal.Gui.ViewBase;
#endif

/// <summary>Explicit diagnostic-candidate driver inside the real native application process.</summary>
internal static class MeasureNativeImportComparison
{
    private static object? _root;
    private static string? _input;
    private static readonly List<object> Samples = [];
    private static readonly List<OwnerCycle> Owners = [];
    private static readonly MemoryResult[] MemoryResults = new MemoryResult[20];
    private static readonly long[] WarmHeaps = new long[6];
    private static readonly int[] WarmCheckpoints = new int[6];
    private static readonly object Unobserved = new();
    private static readonly OwnerCycle WarmOwner = new();
    private static int _memoryCycle = -1;
    private static string _stage = "starting";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static long _liveAtCheckpoint, _allocatedAtCheckpoint, _peakUpperBound;
    private static int _checkpoints;
    private static bool _memoryEnabled;

    public static void Attach(object root)
    {
        // The partial-save driver is bound by TerminalApplication before the owner loop starts.
        if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_MODE") == "partial-save") return;
        if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_MODE") == "preparation")
        {
            MeasureNativePreparation.Attach(root);
            return;
        }
        if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_INPUT") is not { Length: > 0 } input)
            return;
        _root = root;
        _input = input;
        _ = RunAsync();
    }

    private static async Task RunAsync()
    {
        string output = Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_OUTPUT") ??
            throw new InvalidOperationException("native-probe-output-required");
        try
        {
            await PrepareClientAsync().ConfigureAwait(continueOnCapturedContext: true);
            bool memory = Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_MODE") == "memory";
            if (memory) await MeasureMemoryAsync().ConfigureAwait(continueOnCapturedContext: true);
            else await MeasureTimingAsync().ConfigureAwait(continueOnCapturedContext: true);
            await WriteReceiptAsync(output, Receipt(memory)).ConfigureAwait(continueOnCapturedContext: true);
            // This process exists only for the explicitly opted-in measurement.
            // Teardown is not evidence of the ordinary application's close flow.
            Environment.Exit(0);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Report only the error type and probe stage, without private values or paths.
            await WriteReceiptAsync(output, new
            {
                error = exception.GetType().Name, stage = _stage, samples = Samples, warmHeaps = WarmHeaps,
                completedMemoryCycles = MemoryResults.Count(result => result.Checkpoints > 0)
            }).ConfigureAwait(continueOnCapturedContext: true);
            Environment.Exit(1);
        }
    }

    private static async Task PrepareClientAsync()
    {
        _stage = "ready";
        await ReadyAsync().ConfigureAwait(continueOnCapturedContext: true);
        await UiAsync(() =>
        {
            if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_ARTIFACT") is not { Length: > 0 } artifact)
                throw new InvalidOperationException("native-probe-artifact-required");
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            Shell.Publisher.ArtifactId = artifact;
            if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_DIRECTION") is { } direction)
            {
                Shell.Workspace.SelectedLocale = Form.Definition.Locales.FirstOrDefault(locale =>
                    Form.Definition.Localization.Direction(locale) == direction)
                    ?? throw new InvalidOperationException("native-probe-direction-unavailable");
            }
#else
            TerminalWindow.SelectProbeArtifact(artifact);
#endif
        }).ConfigureAwait(continueOnCapturedContext: true);
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
        await UiAsync(() => ((MainWindow)_root!).FindControl<Control>("Import")!.BringIntoView()).ConfigureAwait(continueOnCapturedContext: true);
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
#endif
    }

    private static async Task MeasureMemoryAsync()
    {
        InstallMemoryObservers();
        // Warmup and observation share the complete acquisition, UI, owner and collection recipe.
        for (int sample = 0; sample < 26; sample++)
        {
            bool warming = sample < WarmHeaps.Length;
            _stage = "memory";
            long baseline = GC.GetTotalMemory(forceFullCollection: true);
            _liveAtCheckpoint = baseline;
            _allocatedAtCheckpoint = GC.GetTotalAllocatedBytes(precise: true);
            _peakUpperBound = baseline;
            _checkpoints = 0;
            _memoryCycle = warming ? -1 : sample - WarmHeaps.Length;
            await CompareAsync(sample, "memory").ConfigureAwait(continueOnCapturedContext: true);
            MemoryCheckpoint();
            _memoryCycle = -1;
            long retiredHeap = GC.GetTotalMemory(forceFullCollection: true);
            if (warming)
            {
                WarmHeaps[sample] = retiredHeap;
                WarmCheckpoints[sample] = _checkpoints;
            }
            else MemoryResults[sample - WarmHeaps.Length] =
                new(Peak: _peakUpperBound, Retired: retiredHeap, _checkpoints, baseline);
        }
    }

    private static async Task MeasureTimingAsync()
    {
        for (int sample = 0; sample < 46; sample++)
        {
            _stage = "comparison";
            await CompareAsync(sample, sample == 0 ? "first" : sample <= 5 ? "warmup" : "warm").ConfigureAwait(continueOnCapturedContext: true);
        }
        for (int sample = 0; sample < 46; sample++)
        {
            _stage = "cancellation";
            await CancelAsync(sample).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    private static object Receipt(bool memory) => new
        {
            process = Environment.ProcessId, framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            culture = System.Globalization.CultureInfo.CurrentUICulture.Name,
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            direction = Shell.Workspace.FlowDirection.ToString(),
#else
            direction = "left-to-right terminal grid; resource culture recorded separately",
#endif
            mode = memory ? "memory" : "timing",
            measurement = "Actual application entrypoint, real client commands, physical input and cooperative scheduler. Diagnostic compiler inputs; not byte-identical normal release.",
            samples = Samples,
            warmHeaps = memory ? WarmHeaps : null,
            warmCheckpoints = memory ? WarmCheckpoints : null,
            warmOwners = memory ? WarmOwner.Snapshot() : null,
            warmPositive = memory && WarmOwner.Positive,
            diagnosticHistoryMode = DiagnosticHistoryMode(),
            memoryCycles = memory ? MemoryResults.Select((result, index) => new
            {
                cycle = index + 1, conservativeWholeHeapPeakBytes = result.Peak,
                baselineHeapBytes = result.Baseline,
                retiredHeapBytes = result.Retired, checkpoints = result.Checkpoints,
                owners = Owners[index].Snapshot(), positive = Owners[index].Positive
            }).ToArray() : null,
            finalOwners = memory ? Owners.Select(owner => owner.Snapshot()).ToArray() : null
        };

    private static async Task WriteReceiptAsync(string output, object receipt)
    {
        string pending = output + ".pending";
        await File.WriteAllTextAsync(path: pending, contents: JsonSerializer.Serialize(receipt, JsonOptions))
            .ConfigureAwait(continueOnCapturedContext: true);
        File.Move(sourceFileName: pending, destFileName: output);
    }

    private static void MemoryCheckpoint()
    {
        if (!_memoryEnabled) return;
        // Full live heap plus every allocation until the next checkpoint is an
        // inclusive peak upper bound. This intrusive path never runs in timing mode.
        long allocated = GC.GetTotalAllocatedBytes(precise: true);
        _peakUpperBound = Math.Max(val1: _peakUpperBound, val2: _liveAtCheckpoint + allocated - _allocatedAtCheckpoint);
        _liveAtCheckpoint = GC.GetTotalMemory(forceFullCollection: true);
        _allocatedAtCheckpoint = GC.GetTotalAllocatedBytes(precise: true);
        _checkpoints++;
    }

    private static void InstallMemoryObservers()
    {
        _memoryEnabled = true;
        // Allocate the meter's own retained state before warming the no-proposal baseline.
        for (int index = 0; index < 20; index++) Owners.Add(new());
        NativeImportComparisonProbe.Checkpoint = MemoryCheckpoint;
        NativeImportComparisonProbe.Input = static (owner, bytes) =>
        {
            OwnerCycle owned = _memoryCycle < 0 ? WarmOwner : Owners[_memoryCycle];
            owned.InputOwner.SetTarget(owner);
            owned.Input.SetTarget(bytes);
        };
        NativeImportComparisonProbe.DisposeInput = static bytes =>
        {
            OwnerCycle owned = _memoryCycle < 0 ? WarmOwner : Owners[_memoryCycle];
            owned.InputDisposed++;
            owned.InputCleared = bytes.All(value => value == 0);
        };
        NativeImportComparisonProbe.Proposal = static (owner, evidence, answers, assignments) =>
        {
            OwnerCycle owned = _memoryCycle < 0 ? WarmOwner : Owners[_memoryCycle];
            owned.Proposals++;
            owned.Proposal.SetTarget(owner);
            owned.Evidence.SetTarget(evidence ?? throw new InvalidOperationException("native-probe-evidence-absent"));
            owned.Answers.SetTarget(answers ?? throw new InvalidOperationException("native-probe-answers-absent"));
            owned.Assignments.SetTarget(assignments ?? throw new InvalidOperationException("native-probe-assignments-absent"));
        };
        NativeImportComparisonProbe.DisposeProposal = static _ =>
        {
            (_memoryCycle < 0 ? WarmOwner : Owners[_memoryCycle]).ProposalDisposed++;
        };
    }

    private static async Task CompareAsync(int sample, string phase)
    {
        long start = Stopwatch.GetTimestamp();
        Task physical = Task.CompletedTask;
        double acknowledgment = 0;
        await UiAsync(() =>
        {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            DesktopShellViewModel shell = Shell;
            shell.ImportReview.ExistingFilePath = _input!;
            shell.ImportReview.ImportPurposeIndex = 0;
            physical = shell.ImportReview.ImportFileAsync();
#else
            physical = TerminalWindow.StartProbeImport(_input!);
#endif
            acknowledgment = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }).ConfigureAwait(continueOnCapturedContext: true);
        await physical.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
        await UiAsync(() => ((MainWindow)_root!).FindControl<Control>("ImportComparison")!.BringIntoView()).ConfigureAwait(continueOnCapturedContext: true);
#endif
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
        double reportMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        await UiAsync(ObserveComparison).ConfigureAwait(continueOnCapturedContext: true);
        long navigation = Stopwatch.GetTimestamp();
        bool navigated = false;
        await UiAsync(() =>
        {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            if (Shell.ImportReview.CanNextImportPage)
            {
                Shell.ImportReview.NextImportPageCommand.Execute(null);
                navigated = true;
            }
#else
            if (Form.ImportComparison!.RetainedFindingCount > 0)
            {
                TerminalWindow.NextProbeFinding();
                navigated = true;
            }
#endif
        }).ConfigureAwait(continueOnCapturedContext: true);
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
        double navigationMs = Stopwatch.GetElapsedTime(navigation).TotalMilliseconds;
        long schema = Stopwatch.GetTimestamp();
        bool explained = false;
        await UiAsync(() =>
        {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            ImportFindingViewModel? finding = Shell.ImportReview.ImportFindings.FirstOrDefault(item => item.CanExplain);
            if (finding is not null) { finding.ExplainCommand.Execute(null); explained = true; }
#else
            // The native Next finding control publishes schema explanation together with the finding.
            explained = navigated;
#endif
        }).ConfigureAwait(continueOnCapturedContext: true);
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
        double schemaMs = Stopwatch.GetElapsedTime(schema).TotalMilliseconds;
        await UiAsync(() =>
        {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            Shell.ImportReview.ClearImportComparisonCommand.Execute(null);
#else
            TerminalWindow.ClearProbeState();
#endif
        }).ConfigureAwait(continueOnCapturedContext: true);
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
        await UiAsync(() =>
        {
            if (Form.ImportComparison is not null) throw new InvalidOperationException("native-probe-retirement-failed");
            ClearDiagnosticHistory();
        }).ConfigureAwait(continueOnCapturedContext: true);
        if (phase != "memory")
            Samples.Add(new { phase, sample, acknowledgmentMs = acknowledgment, reportMs, navigated, navigationMs, explained, schemaMs });
    }

    private static void ObserveComparison()
    {
        if (Form.ImportComparison is null) throw new InvalidOperationException("native-probe-report-absent");
        if (!_memoryEnabled) return;
        OwnerCycle owned = _memoryCycle < 0 ? WarmOwner : Owners[_memoryCycle];
        owned.Positive = owned.Proposal.TryGetTarget(out _) && owned.Evidence.TryGetTarget(out _) &&
            owned.Answers.TryGetTarget(out _) && owned.Assignments.TryGetTarget(out _);
    }

    private static string DiagnosticHistoryMode()
    {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
        return "not-applicable";
#else
        string mode = Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_CLEAR_HISTORY") ?? "none";
        return mode is "none" or "importPath" or "value" or "status" or "all"
            ? mode : throw new InvalidOperationException("native-probe-history-mode-invalid");
#endif
    }

    private static void ClearDiagnosticHistory()
    {
#if !CONFIGURATOR_DESKTOP_NATIVE_PROBE
        TerminalWindow.ClearProbeHistory(DiagnosticHistoryMode());
#endif
    }

    private static async Task CancelAsync(int sample)
    {
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        NativeImportComparisonProbe.ReadComplete = () => read.TrySetResult();
        Task physical = Task.CompletedTask;
        await UiAsync(() =>
        {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            Shell.ImportReview.ExistingFilePath = _input!;
            physical = Shell.ImportReview.ImportFileAsync();
#else
            physical = TerminalWindow.StartProbeImport(_input!);
#endif
        }).ConfigureAwait(continueOnCapturedContext: true);
        await read.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        long started = Stopwatch.GetTimestamp();
        double logicalMs = 0;
        bool cancelledWhilePending = false;
        long[] before = [];
        long[] after = [];
        await UiAsync(() =>
        {
            cancelledWhilePending = !physical.IsCompleted;
            before = Form.ReadImportOwnershipProbeState();
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
            Shell.CancelCommand.Execute(null);
#else
            TerminalWindow.CancelProbeImport();
#endif
            after = Form.ReadImportOwnershipProbeState();
            logicalMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }).ConfigureAwait(continueOnCapturedContext: true);
        try { await physical.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true); }
        catch (OperationCanceledException) { }
        double physicalMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        await PaintAsync().ConfigureAwait(continueOnCapturedContext: true);
        double feedbackPaintMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        await UiAsync(() =>
        {
            if (Form.ImportComparison is not null) throw new InvalidOperationException("native-probe-late-publication");
        }).ConfigureAwait(continueOnCapturedContext: true);
        NativeImportComparisonProbe.ReadComplete = null;
        Samples.Add(new
        {
            phase = "cancellation", sample, cancelledWhilePending, before, after,
            logicalMs, physicalMs, feedbackPaintMs
        });
    }

    private static Task ReadyAsync()
    {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return ObserveAsync();
        async Task ObserveAsync()
        {
            await UiAsync(() =>
            {
                if (Shell.ImportReview.CanImport) { ready.TrySetResult(); return; }
                PropertyChangedEventHandler? changed = null;
                changed = (_, _) =>
                {
                    if (!Shell.ImportReview.CanImport) return;
                    Shell.ImportReview.PropertyChanged -= changed;
                    ready.TrySetResult();
                };
                Shell.ImportReview.PropertyChanged += changed;
            }).ConfigureAwait(continueOnCapturedContext: true);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        }
#else
        return Task.CompletedTask;
#endif
    }

    private static Task UiAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Run()
        {
            try { action(); done.TrySetResult(); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Deliver the UI callback failure to the awaiting diagnostic operation.
                done.TrySetException(exception);
            }
        }
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
        Dispatcher.UIThread.Post(Run);
#else
        TerminalWindow.ProbeApplication.Invoke(Run);
#endif
        return done.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static async Task PaintAsync()
    {
#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
        // A second frame is a conservative endpoint beyond the updated scene.
        for (int index = 0; index < 2; index++)
        {
            var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await UiAsync(() => ((MainWindow)_root!).RequestAnimationFrame(_ => rendered.TrySetResult())).ConfigureAwait(continueOnCapturedContext: true);
            await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        }
#else
        await UiAsync(() =>
        {
            ((View)_root!).SetNeedsDraw();
            TerminalWindow.ProbeApplication.LayoutAndDraw(forceRedraw: true);
        }).ConfigureAwait(continueOnCapturedContext: true);
#endif
    }

#if CONFIGURATOR_DESKTOP_NATIVE_PROBE
    private static DesktopShellViewModel Shell => (DesktopShellViewModel)((MainWindow)_root!).DataContext!;
    private static DefinitionFormModel Form => Shell.Workspace.Form!;
#else
    private static TerminalWindow TerminalWindow => (TerminalWindow)_root!;
    private static DefinitionFormModel Form => TerminalWindow.ProbeForm;
#endif

    private sealed class OwnerCycle
    {
        internal readonly WeakReference<object> InputOwner = new(Unobserved);
        internal readonly WeakReference<object> Input = new(Unobserved);
        internal readonly WeakReference<object> Proposal = new(Unobserved);
        internal readonly WeakReference<object> Evidence = new(Unobserved);
        internal readonly WeakReference<object> Answers = new(Unobserved);
        internal readonly WeakReference<object> Assignments = new(Unobserved);
        internal int Proposals, InputDisposed, ProposalDisposed;
        internal bool InputCleared, Positive;
        internal int[] Snapshot() =>
        [
            Proposals, InputDisposed, InputCleared ? 1 : 0, ProposalDisposed,
            Alive(InputOwner), Alive(Input), Alive(Proposal), Alive(Evidence), Alive(Answers), Alive(Assignments)
        ];
        private static int Alive(WeakReference<object>? reference) =>
            reference is not null && reference.TryGetTarget(out _) ? 1 : 0;
    }

    private readonly record struct MemoryResult(long Peak, long Retired, int Checkpoints, long Baseline);
}
