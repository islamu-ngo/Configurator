namespace Configurator.Terminal.Views.Windows;

using Configurator.Presentation;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Engineering;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using global::Terminal.Gui.App;

internal sealed partial class TerminalWindow
{
    internal IApplication ProbeApplication => _application;
    internal DefinitionFormModel ProbeForm => _operation.Form;
    internal Definition ProbeRelease => _profiles?.Target ?? throw new InvalidOperationException("probe-release-required");

    internal void SelectProbeArtifact(string artifact) => _operation.ArtifactId = artifact;

    internal Task StartProbeImport(string path)
    {
        ImportPathInput.Text = path;
        ImportSelected();
        return ImportCompletion;
    }

    internal void NextProbeFinding() => NextComparisonFinding();
    internal void ClearProbeState() => ClearPrivateState();
    internal void CancelProbeImport() => CancelImport();

    internal Task StartProbePreparation()
    {
        Prepare();
        return PreparationCompletion;
    }

    internal Task StartProbeSave()
    {
        Save();
        return _workspace.WaitForPendingOperationsAsync();
    }

    internal void CancelProbePreparation()
    {
        Configurator.Engineering.MeasureNativePreparation.CancelRequestedToken();
        _operation.Invalidate();
    }

    internal Task CancelProbeSave() => _workspace.RequestCancellationAsync();
    internal bool ProbePrepared => _operation.IsPrepared;
    internal ProtectedArtifactPublicationReceipt? ProbeReceipt => _operation.LatestPublication;
    internal string? ProbeOutputDirectory { set => _operation.ProbeDirectory = value; }

    internal void SelectProbePartialOutputs()
    {
        foreach (string id in TerminalPartialSaveProbe.ArtifactIds)
        {
            _operation.ArtifactId = id;
            if (!_operation.CurrentArtifactSelected) _operation.ToggleCurrentArtifact();
        }
        if (!_operation.SelectedArtifactIds.SequenceEqual(TerminalPartialSaveProbe.ArtifactIds))
            throw new InvalidOperationException("partial-save-selection-refused");
    }

    internal bool ProbePartialResultCurrent => Publication.Receipt is { IsSettled: true } receipt
        && receipt.AttemptId == _operation.LatestPublication?.AttemptId;

    internal void FailProbePartialSave()
    {
        ExitCode = 70;
        RequestStopFromSignal();
    }

    internal void ClearProbeHistory(string mode)
    {
        if (mode is "importPath" or "all") ImportPathInput.ClearHistoryChanges();
        if (mode is "value" or "all") PublicInput.ClearHistoryChanges();
        if (mode is "status" or "all") ProbeStatusView.ClearHistoryChanges();
    }
}

/// <summary>Fixed synthetic create-only conflict journey inside the actual diagnostic Terminal process.</summary>
internal sealed class TerminalPartialSaveProbe
{
    private const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    internal static IReadOnlyList<string> ArtifactIds { get; } = Array.AsReadOnly<string>(["first", "second"]);
    private static readonly string[] FileNames = ["phase4-first.json", "phase4-second.json"];
    private static readonly byte[] ConcurrentBytes = Encoding.UTF8.GetBytes("phase4-fixed-concurrent-target\n");
    private readonly string _directory;
    private readonly string _report;
    private readonly ArtifactDigest _digest;
    private int _outcomes;
    private bool _conflictCreated;
    private bool _firstVerifiedBeforeConflict;

    private TerminalPartialSaveProbe(string directory, string report, ArtifactDigest digest)
    {
        _directory = directory;
        _report = report;
        _digest = digest;
    }

    internal static TerminalPartialSaveProbe? Bind(Definition definition)
    {
        if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_MODE") != "partial-save") return null;
        if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("partial-save-host-refused");
        string directory = Directory.GetCurrentDirectory();
        string? output = Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_OUTPUT");
        if (!MatchesFixture(definition)
            || Directory.EnumerateFileSystemEntries(directory).Any()
            || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0
            || string.IsNullOrWhiteSpace(output) || !Path.IsPathFullyQualified(output))
            throw new InvalidOperationException("partial-save-binding-refused");
        string report = ResolveReportPath(directory: directory, output: output);
        return new(directory: directory, report: report, definition.Digest);
    }

    private static bool MatchesFixture(Definition definition)
    {
        Definition expected = DefinitionCodec.ParseJson(NativePreparationFixture.CreatePartialSave());
        return definition.Digest == expected.Digest
            && definition.Preparation.Artifacts.Select(artifact => artifact.Id).SequenceEqual(ArtifactIds)
            && definition.Preparation.Artifacts.Select(artifact => artifact.FileName).SequenceEqual(FileNames);
    }

    private static string ResolveReportPath(string directory, string output)
    {
        string report = Path.GetFullPath(output);
        if (report.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || report == directory || File.Exists(report) || Directory.Exists(report))
            throw new InvalidOperationException("partial-save-report-refused");
        return report;
    }

    private void RequireBoundDirectory()
    {
        if (!string.Equals(a: Directory.GetCurrentDirectory(), b: _directory, StringComparison.Ordinal)
            || (File.GetAttributes(_directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("partial-save-directory-changed");
    }

    private static bool IsFirstWrite(ProtectedArtifactBundleOutcome outcome) =>
        outcome.ArtifactId == "first" && outcome.Result is
            { Status: ProtectedArtifactStatus.Written, InstallationEstablished: true, VerificationSucceeded: true, CleanupFailed: false };

    private static bool IsSecondConflict(ProtectedArtifactBundleOutcome outcome) =>
        outcome.ArtifactId == "second" && outcome.Result is
            { Status: ProtectedArtifactStatus.TargetChanged, InstallationEstablished: false, VerificationSucceeded: false, CleanupFailed: false };

    internal void ObserveOutcome(ProtectedArtifactBundleOutcome outcome)
    {
        if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("partial-save-host-refused");
        RequireBoundDirectory();
        _outcomes++;
        if (_outcomes == 1 && IsFirstWrite(outcome))
        {
            string first = Path.Combine(path1: _directory, path2: "phase4-first.json");
            _firstVerifiedBeforeConflict = File.ReadAllBytes(first).SequenceEqual(ExpectedOutput())
                && File.GetUnixFileMode(first) == PrivateMode;
            if (!_firstVerifiedBeforeConflict) throw new InvalidOperationException("partial-save-first-write-refused");
            using (var conflict = new FileStream(Path.Combine(path1: _directory, path2: "phase4-second.json"), new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = PrivateMode
            }))
            {
                conflict.Write(ConcurrentBytes);
                conflict.Flush(flushToDisk: true);
            }
            _conflictCreated = true;
        }
        else if (_outcomes != 2 || !_conflictCreated || !IsSecondConflict(outcome))
            throw new InvalidOperationException("partial-save-outcome-refused");
    }

    internal void Attach(TerminalWindow window) => _ = Task.Run(() => RunAsync(window));

    // Keep every completed observation for a failure report, even when a later checkpoint times out.
    private sealed class Observation
    {
        internal MeasureNativePreparation.TerminalPaintObservation? Paint { get; set; }
        internal ProtectedArtifactPublicationReceipt? Receipt { get; set; }
        internal bool PreparedBefore { get; set; }
        internal bool ReadyAfter { get; set; } = true;
        internal bool ResultCurrent { get; set; }
        internal bool ResultCycle { get; set; }
        internal bool FirstComplete { get; set; }
        internal bool ConcurrentUnchanged { get; set; }
        internal bool ModesPrivate { get; set; }
        internal bool NoExtraFiles { get; set; }
        internal bool FilesVerified => FirstComplete && ConcurrentUnchanged && ModesPrivate && NoExtraFiles;
    }

    private async Task RunAsync(TerminalWindow window)
    {
        if (!OperatingSystem.IsLinux()) { Environment.Exit(70); return; }
        var observed = new Observation();
        string? error = null;
        string? locale = Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_UI_CULTURE");
        try
        {
            RequireBoundDirectory();
            await ObservePreparationAsync(window, observed, locale).ConfigureAwait(continueOnCapturedContext: false);
            await ObservePublicationAsync(window, observed).ConfigureAwait(continueOnCapturedContext: false);
            await ObserveResultAsync(window, observed).ConfigureAwait(continueOnCapturedContext: false);
            await VerifyFilesAsync(observed).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Keep the failure code and exclude raw output paths and file content.
            error = "partial-save-observation-failed";
        }
        finally { observed.Paint?.Dispose(); }

        try
        {
            byte[] report = SerializeReport(observed, locale: locale, error: error);
            await WriteReportAsync(report).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Fail the probe if its private, create-only receipt could not be established.
            error = "partial-save-report-failed";
        }
        try
        {
            await UiAsync(window, () =>
            {
                if (error is null) window.RequestStopFromSignal();
                else window.FailProbePartialSave();
            }).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Exit the diagnostic process if the terminal can no longer accept a stop request.
            Environment.Exit(70);
        }
    }

    private async Task ObservePreparationAsync(TerminalWindow window, Observation observed, string? locale)
    {
        Task preparation = Task.CompletedTask;
        Task preparationReadyCycle = Task.CompletedTask;
        await UiAsync(window, () =>
        {
            if (window.ProbeRelease.Digest != _digest)
                throw new InvalidOperationException("partial-save-definition-changed");
            if (locale is not ("en" or "ar") || !window.ProbeForm.SelectLocale(locale))
                throw new InvalidOperationException("partial-save-locale-refused");
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(locale);
            window.SelectProbePartialOutputs();
            observed.Paint = new(window, 0);
            preparationReadyCycle = observed.Paint.ObserveCurrentResult(() => window.ProbePrepared);
            preparation = window.StartProbePreparation();
        }).ConfigureAwait(continueOnCapturedContext: false);
        await preparation.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: false);
        await preparationReadyCycle.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task ObservePublicationAsync(TerminalWindow window, Observation observed)
    {
        Task publication = Task.CompletedTask;
        Task currentResultCycle = Task.CompletedTask;
        await UiAsync(window, () =>
        {
            observed.PreparedBefore = window.ProbePrepared;
            if (!observed.PreparedBefore) throw new InvalidOperationException("partial-save-not-prepared");
            observed.Paint!.Dispose();
            observed.Paint = new(window, 1);
            currentResultCycle = observed.Paint.ObserveCurrentResult(() => window.ProbePartialResultCurrent);
            publication = window.StartProbeSave();
        }).ConfigureAwait(continueOnCapturedContext: false);
        await publication.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: false);
        await currentResultCycle.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task ObserveResultAsync(TerminalWindow window, Observation observed)
    {
        Task cycle = Task.CompletedTask;
        await UiAsync(window, () =>
        {
            observed.Receipt = window.ProbeReceipt;
            observed.ReadyAfter = window.ProbePrepared;
            observed.ResultCurrent = window.ProbePartialResultCurrent;
            if (!HasExpectedResult(observed) || window.ExitCode != 4)
                throw new InvalidOperationException("partial-save-result-refused");
            cycle = observed.Paint!.ObserveLatest("partial-result-observed");
        }).ConfigureAwait(continueOnCapturedContext: false);
        await cycle.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: false);
        await UiAsync(window, () =>
        {
            observed.ResultCycle = observed.Paint!.CurrentResultCycleObserved && window.ProbePartialResultCurrent;
            if (!observed.ResultCycle) throw new InvalidOperationException("partial-save-result-draw-missing");
        }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static bool HasExpectedResult(Observation observed) =>
        observed.Receipt is { IsSettled: true, IsUnknown: false, Failed: false, CleanupFailed: false } receipt
        && receipt.CompletionCode == ProtectedArtifactBundleCompletionCode.Completed
        && receipt.Outcomes.Count == 2 && !observed.ReadyAfter && observed.ResultCurrent
        && IsFirstWrite(receipt.Outcomes[0]) && IsSecondConflict(receipt.Outcomes[1]);

    private async Task VerifyFilesAsync(Observation observed)
    {
        if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("partial-save-host-refused");
        RequireBoundDirectory();
        string first = Path.Combine(path1: _directory, path2: "phase4-first.json");
        string second = Path.Combine(path1: _directory, path2: "phase4-second.json");
        observed.FirstComplete = (await File.ReadAllBytesAsync(first).ConfigureAwait(continueOnCapturedContext: false)).SequenceEqual(ExpectedOutput());
        observed.ConcurrentUnchanged = (await File.ReadAllBytesAsync(second).ConfigureAwait(continueOnCapturedContext: false)).SequenceEqual(ConcurrentBytes);
        observed.ModesPrivate = File.GetUnixFileMode(first) == PrivateMode && File.GetUnixFileMode(second) == PrivateMode;
        observed.NoExtraFiles = Directory.EnumerateFileSystemEntries(_directory).Select(Path.GetFileName)
            .Order(StringComparer.Ordinal).SequenceEqual(FileNames);
        if (!_firstVerifiedBeforeConflict || !_conflictCreated || _outcomes != 2 || !observed.FilesVerified)
            throw new InvalidOperationException("partial-save-physical-facts-refused");
    }

    private byte[] SerializeReport(Observation observed, string? locale, string? error) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = "0.0.1", diagnosticCandidate = true,
            recipe = "terminal-partial-save-fixed-conflict-natural-result-v1",
            locale,
            definitionDigest = _digest.Value,
            fixtureSha256 = Convert.ToHexStringLower(SHA256.HashData(NativePreparationFixture.CreatePartialSave())),
            expectedOutputSha256 = Convert.ToHexStringLower(SHA256.HashData(ExpectedOutput())),
            candidateAssemblies = new[]
            {
                typeof(TerminalWindow).Assembly, typeof(Definition).Assembly,
                typeof(DefinitionFormModel).Assembly, typeof(ProtectedArtifactWriter).Assembly
            }.Select(assembly => new
            {
                name = assembly.GetName().Name,
                sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assembly.Location)))
            }).ToArray(),
            completed = error is null, error, preparedBefore = observed.PreparedBefore, readinessInvalidated = !observed.ReadyAfter,
            resultCurrent = observed.ResultCurrent, naturalCurrentResultCycle = observed.ResultCycle,
            firstVerifiedBeforeConflict = _firstVerifiedBeforeConflict, conflictCreated = _conflictCreated,
            firstComplete = observed.FirstComplete, concurrentUnchanged = observed.ConcurrentUnchanged,
            modes0600 = observed.ModesPrivate, noExtraFiles = observed.NoExtraFiles,
            outcomes = observed.Receipt?.Outcomes.Select(outcome => new
            {
                artifact = outcome.ArtifactId, status = outcome.Result?.Status.ToString(),
                installed = outcome.Result?.InstallationEstablished, verified = outcome.Result?.VerificationSucceeded,
                cleanupFailed = outcome.Result?.CleanupFailed
            }).ToArray(),
            expectedProcessExit = error is null ? 4 : (int?)null,
            closePending = true
        });

    private async Task WriteReportAsync(byte[] report)
    {
        if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("partial-save-host-refused");
        if (report.Length > 16384) throw new InvalidOperationException("partial-save-report-size-refused");
        using var stream = new FileStream(_report, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.Asynchronous, UnixCreateMode = PrivateMode
        });
        await stream.WriteAsync(report).ConfigureAwait(continueOnCapturedContext: false);
        await stream.FlushAsync().ConfigureAwait(continueOnCapturedContext: false);
        RandomAccess.FlushToDisk(stream.SafeFileHandle);
        if (File.GetUnixFileMode(_report) != PrivateMode)
            throw new InvalidOperationException("partial-save-report-mode-refused");
    }

    private static Task UiAsync(TerminalWindow window, Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ProbeApplication.AddTimeout(TimeSpan.Zero, () =>
        {
            try { action(); done.TrySetResult(); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Settle the dispatch waiter with a value-free fault when the UI action fails.
                done.TrySetException(new InvalidOperationException("partial-save-owner-action-failed"));
            }
            return false;
        });
        return done.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static byte[] ExpectedOutput()
    {
        string value = new('x', 65536);
        return Encoding.UTF8.GetBytes("{\"a\":\"" + value + "\",\"b\":\"" + value
            + "\",\"c\":\"" + value + "\",\"d\":\"" + value + "\"}");
    }
}
