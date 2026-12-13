namespace Configurator.Desktop.NativeHost;

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static readonly string[] ProfileChecks =
    [
        "D31-profile-library-custody", "D32-profile-controls-focus",
        "D33-profile-protected-target"
    ];
    private static readonly string[] RequiredChecks =
    [
        "D01-offline-intake", "D02-typed-controls", "D03-activation-disclosure",
        "D04-json-yaml-dotenv-import", "D05-current-composable-preparation",
        "D06-protected-single-conflict", "D07-bundle-preflight-recovery",
        "D09-edit-cancel-stale-import", "D10-value-free-feedback-retry",
        "D12-event-one-tenant", "D12-event-two-tenants", "D12-event-three-tenants",
        "D09-close-disposes-workspace", "D14-physical-settlement-receipt",
        "D15-close-drain-settles", "D16-close-deadline-unknown", "D17-close-stay-force",
        "D18-shared-editing-presence-localized-actions",
        "D19-typed-map-variant-null-reset-locale",
        "D20-read-only-import-comparison", "D21-secret-generation-validation",
        "D22-deployment-context-destinations",
        "D23-root-map-literal-controls", "D24-root-variant-retirement",
        "D25-appearance-preference", "D26-guided-root-correction",
        "D27-responsive-scale-focus", "D28-collection-page-identity",
        "D29-private-metadata-discovery", "D30-selected-output-review",
        .. ProfileChecks
    ];
    private static readonly HashSet<string> Completed = new(StringComparer.Ordinal);
    private static string _currentCheck = "native-startup";
    private static string _currentStep = "startup";
    private static string? _captureDirectory;
    private static string? _framebufferDirectory;

    [STAThread]
    public static int Main(string[] args)
    {
        bool profilesOnly = args.Length >= 5 && args[4] == "--profiles-only";
        bool envSchemaOnly = args.Length >= 5 && args[4] == "--env-schema-only";
        int optionOffset = profilesOnly || envSchemaOnly ? 5 : 4;
        string[] requiredChecks = envSchemaOnly ? ["standalone-env-schema"] : profilesOnly ? ProfileChecks : RequiredChecks;
        if ((args.Length != optionOffset && args.Length != optionOffset + 2) ||
            args[0] != "--expected-rid" || args[1] != "linux-x64" ||
            args[2] != "--minimum-expected-checks" ||
            !int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out int minimum) ||
            minimum != requiredChecks.Length || RequiredChecks.Length != 33 || ProfileChecks.Length != 3)
            return Reject("arguments-invalid");
        if (args.Length == optionOffset + 2)
        {
            if (!Path.IsPathFullyQualified(args[optionOffset + 1]))
                return Reject("arguments-invalid");
            string directory = args[optionOffset + 1];
            switch (args[optionOffset])
            {
                case "--capture-directory": _captureDirectory = directory; break;
                case "--framebuffer-directory" when !profilesOnly: _framebufferDirectory = directory; break;
                default: return Reject("arguments-invalid");
            }
            Directory.CreateDirectory(directory);
        }
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return Reject("expected-rid-mismatch");
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
            return Reject("native-x11-display-required");
        string culture = Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_UI_CULTURE") ?? "en";
        if (culture is not ("en" or "ar")) return Reject("native-ui-culture-invalid");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;

        // A stalled startup or UI dispatcher must also fail within a bounded wall-clock interval.
        var elapsed = Stopwatch.StartNew();
        using var watchdog = new Timer(_ =>
        {
            Console.Error.WriteLine($"native-qualification:timeout:{_currentCheck}:{_currentStep}");
            Environment.Exit(1);
        }, null, dueTime: TimeSpan.FromSeconds(90), period: Timeout.InfiniteTimeSpan);
        try
        {
            using var lifetime = new ClassicDesktopStyleApplicationLifetime { Args = [], ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppBuilder builder = Configurator.Desktop.Composition.Program.BuildAvaloniaApp();
            builder.SetupWithLifetime(lifetime);
            if (lifetime.MainWindow is not MainWindow window || window.DataContext is not DesktopShellViewModel shell)
                return Reject("native-application-missing");
            if (window.TryGetPlatformHandle()?.HandleDescriptor != "XID")
                return Reject("native-backend-mismatch");
            window.Opened += (_, _) => Dispatcher.UIThread.Post(async () =>
            {
                int code = 1;
                try
                {
                    Require(window.TryGetPlatformHandle() is { Handle: not 0 }, "native-window-missing");
                    if (envSchemaOnly) await CheckStandaloneEnvSchemaAsync().ConfigureAwait(continueOnCapturedContext: true);
                    else await RunAsync(window, shell, profilesOnly).ConfigureAwait(continueOnCapturedContext: true);
                    Require(Completed.SetEquals(requiredChecks) && Completed.Count >= minimum, "checks-incomplete");
                    if ((_captureDirectory ?? _framebufferDirectory) is { } evidenceDirectory)
                        await File.WriteAllTextAsync(path: Path.Combine(path1: evidenceDirectory, path2: "qualification.json"), contents: JsonSerializer.Serialize(new
                        {
                            schemaVersion = 2,
                            rid = "linux-x64",
                            backend = "X11",
                            uiCulture = CultureInfo.CurrentUICulture.Name,
                            runtime = RuntimeInformation.FrameworkDescription,
                            durationMilliseconds = elapsed.Elapsed.TotalMilliseconds,
                            requiredChecks,
                            completedChecks = Completed.Order(StringComparer.Ordinal).ToArray(),
                            payloadAssemblies = PayloadIdentities()
                        })).ConfigureAwait(continueOnCapturedContext: true);
                    Console.WriteLine($"native-qualification:passed:{Completed.Count}:linux-x64:X11" +
                        (profilesOnly ? ":profiles-only" : envSchemaOnly ? ":env-schema-only" : ""));
                    Console.WriteLine("qualification-limits:manual-dialogs-keyboard-rtl-scaling-assistive-technology-and-published-payload-required");
                    code = 0;
                }
                catch (QualificationException exception)
                {
                    Console.Error.WriteLine($"native-qualification:failed:{_currentCheck}:{exception.Code}");
                }
                catch (DefinitionException exception)
                {
                    Console.Error.WriteLine($"native-qualification:failed:{_currentCheck}:{exception.Code}");
                }
                catch (TimeoutException)
                {
                    Console.Error.WriteLine($"native-qualification:failed:{_currentCheck}:{_currentStep}:operation-timeout");
                }
                catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
                {
                    Console.Error.WriteLine($"native-qualification:failed:{_currentCheck}:{_currentStep}:{exception.GetType().Name}");
                }
                finally
                {
                    shell.Dispose();
                    lifetime.Shutdown(code);
                }
            });
            return lifetime.Start([]);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            return Reject("native-startup-failed");
        }
    }

    private static async Task RunAsync(MainWindow window, DesktopShellViewModel shell, bool profilesOnly)
    {
        FormWorkspaceViewModel workspace = shell.Workspace;
        ArtifactPublisherViewModel publisher = shell.Publisher;
        string directory = Directory.CreateTempSubdirectory("configurator-native-").FullName;
        try
        {
            if (profilesOnly)
            {
                await ProfilesAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);
                return;
            }
            await CaptureAsync(window, "open").ConfigureAwait(continueOnCapturedContext: true);
            _currentCheck = "D01-offline-intake";
            Require(workspace.Form is null && !publisher.CanPrepare && !publisher.CanSave, "default-target");
            await CheckInformationalHostsAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            await CheckFolderPickerAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);
            string invalid = Path.Combine(path1: directory, path2: "invalid.json");
            await File.WriteAllTextAsync(path: invalid, contents: "{}").ConfigureAwait(continueOnCapturedContext: true);
            await LoadAsync(window, shell, invalid, success: false).ConfigureAwait(continueOnCapturedContext: true);
            string definitionPath = Path.Combine(path1: directory, path2: "native-definition.json");
            byte[] definition = NativeDefinition();
            _ = DefinitionCodec.ParseJson(definition);
            await File.WriteAllBytesAsync(definitionPath, definition).ConfigureAwait(continueOnCapturedContext: true);
            await LoadAsync(window, shell, definitionPath, success: true).ConfigureAwait(continueOnCapturedContext: true);
            await CheckOpenWorkspaceCardAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            await CaptureAsync(window, "loaded").ConfigureAwait(continueOnCapturedContext: true);
            Require(shell.Loader.DefinitionPin.Contains(workspace.Profiles!.Target.Digest.Value, StringComparison.Ordinal), "pin-missing");
            window.GetNamedControl<TextBox>("OutputDirectory").Text = directory;
            Require(window.GetNamedControl<ComboBox>("Artifact").SelectedIndex >= 0 &&
                window.GetNamedControl<ComboBox>("Artifact").SelectionBoxItem is not null, "artifact-label-missing");
            Require(window.GetNamedControl<ComboBox>("Experience").SelectedItem is not null &&
                workspace.SelectedExperience?.Id == "configure" &&
                !string.IsNullOrWhiteSpace(workspace.SelectedExperience.Title), "neutral-experience-missing");
            Pass();

            _currentCheck = "D02-typed-controls";
            _currentStep = "scalar-inputs";
            Input<TextBox>(window, "Service name").Text = "Native service";
            Input<TextBox>(window, "Owner name").Text = "Synthetic private owner";
            Input<TextBox>(window, "Owner age").Text = "23";
            var hosts = (ListFieldViewModel)workspace.Fields.Single(field => field.Id == "hosts");
            _currentStep = "list-add";
            Click(CommandButton(window, hosts.AddItemCommand));
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            _currentStep = "list-input";
            Input<TextBox>(window, hosts.Items.Single()).Text = "native.example";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            var values = workspace.Form!.Snapshot().Values;
            Require(values["owner"].GetProperty("age").GetInt32() == 23 &&
                values["hosts"][0].GetString() == "native.example" &&
                Input<TextBox>(window, "Owner name").PasswordChar != '\0', "typed-answer");
            _currentStep = "list-remove";
            Click(CommandButton(window, hosts.Items.Single().RemoveCommand));
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(workspace.Form.Snapshot().Values["hosts"].GetArrayLength() == 0, "list-removal");
            Click(CommandButton(window, hosts.AddItemCommand));
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Input<TextBox>(window, hosts.Items.Single()).Text = "native.example";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D03-activation-disclosure";
            Require(!IsEditorVisible(window, "Port") && !IsEditorVisible(window, "Advanced note"), "inactive-disclosure");
            SelectChoice(window, shell, fieldId: "mode", value: "remote");
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(Editor(window, "Port").IsVisible, "activation");
            long revision = workspace.Form.InputRevision;
            window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = true;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(Editor(window, "Advanced note").IsVisible && Editor(window, "Owner").IsVisible &&
                workspace.Form.InputRevision == revision, "expansion-mutates-input");
            window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = false;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(!IsEditorVisible(window, "Advanced note"), "authored-detail-not-restored");
            window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = true;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Input<TextBox>(window, "Advanced note").Text = "too-long-note";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = false;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(Editor(window, "Advanced note").IsVisible && Editor(window, "Owner").IsVisible, "invalid-hidden");
            Input<TextBox>(window, "Advanced note").Text = "";
            SelectChoice(window, shell, fieldId: "mode", value: "local");
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            await CaptureAsync(window, "edited").ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D04-json-yaml-dotenv-import";
            Review(window, shell, import: true);
            window.GetNamedControl<ComboBox>("ImportPurpose").SelectedIndex = 1;
            foreach (var (id, file, content) in new[]
            {
                ("config", "import.json", "{\"name\":\"JSON imported\"}"),
                ("yaml", "import.yaml", "name: YAML imported\n"),
                ("environment", "import.env", "NAME=dotenv-imported\n")
            })
            {
                _currentStep = "import-" + id;
                Review(window, shell, import: true);
                window.GetNamedControl<ComboBox>("Artifact").SelectedItem = shell.Publisher.Artifacts.Single(item => item.Id == id);
                shell.Navigation.Layout.ConfigureCommand.Execute(null);
                Click(CommandButton(window, workspace.Fields.Single(field => field.Id == "name").ResetCommand));
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                string path = Path.Combine(path1: directory, path2: file);
                await File.WriteAllTextAsync(path: path, contents: content).ConfigureAwait(continueOnCapturedContext: true);
                window.GetNamedControl<TextBox>("ExistingFilePath").Text = path;
                await ActionAsync(window, shell, "Import", () => shell.Status.StartsWith("import-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
                Require(shell.Status == "import-ready", shell.Status switch
                {
                    "import-unreadable" => "import-unreadable",
                    "import-field-invalid" => "import-field-invalid",
                    "import-unsupported" => "import-unsupported",
                    "inputs-changed" => "import-status-invalidated",
                    "validation-invalid" => "import-invalidated-validation",
                    _ => "inverse-import-rejected"
                });
                Require(workspace.Form!.Snapshot().Values["name"].GetString() == (id switch
                { "config" => "JSON imported", "yaml" => "YAML imported", _ => "dotenv-imported" }), "inverse-import");
            }
            Select(window, shell, "config");
            Pass();

            _currentCheck = "D05-current-composable-preparation";
            _currentStep = "invalid-nested-input";
            Input<TextBox>(window, "Owner age").Text = "invalid-integer";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            await ActionAsync(window, shell, "PrepareSelection", () => shell.Status.StartsWith("validation-invalid", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            Require(!publisher.CanSave && workspace.Form!.HasInputErrors, "nested-invalid-omitted");
            _currentStep = "correct-nested-input";
            Input<TextBox>(window, "Owner age").Text = "23";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            _currentStep = "clear-export-selection";
            foreach (string id in publisher.SelectedArtifactIds.ToArray()) Include(window, id, selected: false);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            _currentStep = "prepare-empty-selection";
            Require(!window.GetNamedControl<Button>("PrepareSelection").IsEffectivelyEnabled &&
                !publisher.CanPrepare && !publisher.CanSaveSelection, "empty-selection-ready");
            _currentStep = "inactive-output-excluded";
            Include(window, "remote", selected: true);
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(await publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true) != DesktopPreparationOutcome.Prepared &&
                !publisher.CanSaveSelection, "inactive-selection-ready");
            Select(window, shell, "config");
            _currentStep = "prepare-current-selection";
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Require(publisher.Preparation!.InputRevision == workspace.Form!.InputRevision && publisher.Preparation.Succeeded, "preparation-current");
            Pass();

            _currentCheck = "D06-protected-single-conflict";
            await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            string target = Path.Combine(path1: directory, path2: "service.json");
            await VerifyJsonAsync(path: target, expected: """{"name":"dotenv-imported","owner":{"name":"Synthetic private owner","age":23},"hosts":["native.example"]}""").ConfigureAwait(continueOnCapturedContext: true);
            Require(OperatingSystem.IsLinux() && File.GetUnixFileMode(target) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "single-permissions");
            byte[] original = await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true);
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            Require((await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original) && !publisher.CanSave, "overwrite-or-retained-save");
            Pass();

            _currentCheck = "D07-bundle-preflight-recovery";
            Include(window, "environment", selected: true);
            await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Require(publisher.CanSaveBundle, "bundle-not-ready");
            await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("bundle-save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            Require(!File.Exists(Path.Combine(path1: directory, path2: "service.env")) && (await File.ReadAllBytesAsync(target).ConfigureAwait(continueOnCapturedContext: true)).AsSpan().SequenceEqual(original), "bundle-partial-preflight");
            File.Delete(target);
            await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("bundle-save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            await VerifyJsonAsync(path: target, expected: """{"name":"dotenv-imported","owner":{"name":"Synthetic private owner","age":23},"hosts":["native.example"]}""").ConfigureAwait(continueOnCapturedContext: true);
            Require(await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "service.env")).ConfigureAwait(continueOnCapturedContext: true) == "NAME=dotenv-imported\n", "bundle-environment-bytes");
            Require(OperatingSystem.IsLinux() && File.GetUnixFileMode(Path.Combine(path1: directory, path2: "service.env")) == (UnixFileMode.UserRead | UnixFileMode.UserWrite) && !publisher.CanSaveBundle, "bundle-permissions");
            await LargePartialBundleAsync().ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D09-edit-cancel-stale-import";
            Select(window, shell, "config");
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Input<TextBox>(window, "Service name").Text = "Current edit";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Require(!publisher.CanSave && !publisher.CanSaveBundle, "edit-stale-preparation");
            var delayed = new TaskCompletionSource<ReadOnlyMemory<byte>>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<bool> pending = shell.ImportReview.ImportAsync(_ => delayed.Task);
            Input<TextBox>(window, "Service name").Text = "Later edit";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            delayed.SetResult("{\"name\":\"Stale import\"}"u8.ToArray());
            Require(!await pending.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true) && workspace.Form!.Snapshot().Values["name"].GetString() == "Later edit", "stale-import");
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Click(window.GetNamedControl<Button>("Cancel"));
            Require(!publisher.CanSave && !publisher.CanSaveBundle && !shell.IsSaving, "cancel-stale-preparation");
            Pass();

            _currentCheck = "D10-value-free-feedback-retry";
            window.GetNamedControl<TextBox>("FileName").Text = "../unsafe.json";
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
            Require(!publisher.CanSave && !shell.IsSaving, "failure-not-consumed");
            foreach (Control control in window.GetLogicalDescendants().OfType<Control>())
            {
                RequireSafe(value: AutomationProperties.GetName(control), privatePath: directory);
                RequireSafe(value: AutomationProperties.GetHelpText(control), privatePath: directory);
            }
            RequireSafe(value: window.GetNamedControl<TextBlock>("Status").Text, privatePath: directory);
            RequireSafe(value: window.GetNamedControl<TextBlock>("StatusHelp").Text, privatePath: directory);
            window.GetNamedControl<TextBox>("FileName").Text = "retry.json";
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Require(publisher.CanSave, "retry-unavailable");
            Click(window.GetNamedControl<Button>("Cancel"));
            Pass();

            _currentCheck = "D18-shared-editing-presence-localized-actions";
            await SharedEditingAsync().ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D19-typed-map-variant-null-reset-locale";
            await StructuredEditingAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D20-read-only-import-comparison";
            await ImportComparisonAsync(window, shell, directory: directory, definitionPath: definitionPath).ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D21-secret-generation-validation";
            await SecretControlsAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D22-deployment-context-destinations";
            await DeploymentContextAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D23-root-map-literal-controls";
            await RootMapAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            _currentCheck = "D24-root-variant-retirement";
            await RootVariantAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            await RedesignAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);
            await ProfilesAsync(window, shell, directory).ConfigureAwait(continueOnCapturedContext: true);

            for (int count = 1; count <= 3; count++)
            {
                _currentCheck = count switch { 1 => "D12-event-one-tenant", 2 => "D12-event-two-tenants", _ => "D12-event-three-tenants" };
                await EventAsync(window, shell, directory, count).ConfigureAwait(continueOnCapturedContext: true);
                Pass();
            }

            _currentCheck = "D14-physical-settlement-receipt";
            await PhysicalSettlementAsync().ConfigureAwait(continueOnCapturedContext: true);
            Pass();

            await CloseLifecycleAsync().ConfigureAwait(continueOnCapturedContext: true);

            _currentCheck = "D09-close-disposes-workspace";
            await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Require(!publisher.CanSave && !publisher.CanSaveBundle, "close-retains-preparation");
            Pass();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void Require(bool condition, string code)
    {
        if (!condition) throw new QualificationException(code);
    }
    private static void Pass()
    {
        Require(Completed.Add(_currentCheck), "duplicate-check");
        Console.WriteLine($"native-check:{_currentCheck}:passed");
    }
    private static int Reject(string code)
    {
        Console.Error.WriteLine($"native-qualification:{code}");
        return 1;
    }

    private sealed class QualificationException : Exception
    {
        public QualificationException() : this("qualification-failed") { }
        public QualificationException(string code) : this(code, null) { }
        public QualificationException(string code, Exception? innerException) : base(code, innerException) => Code = code;
        internal string Code { get; }
    }
}
