namespace Configurator.Desktop.NativeHost;

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task EventAsync(MainWindow window, DesktopShellViewModel shell, string directory, int count)
    {
        using var measurement = new EventValidationMeasurement();
        _currentStep = "event-load";
        await LoadAsync(window, shell, Path.Combine(path1: AppContext.BaseDirectory, path2: "Fixtures", path3: "Event", path4: "definition.json"), success: true).ConfigureAwait(continueOnCapturedContext: true);
        SelectChoice(window, shell, fieldId: "operation", value: "configuration-manifest");
        window.GetNamedControl<ComboBox>("Experience").SelectedItem =
            shell.Workspace.Experiences.Single(experience => experience.Id == "declarative-documents");
        window.GetNamedControl<CheckBox>("OptionalEditors").IsChecked = true;
        Select(window, shell, "configuration-manifest");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        _currentStep = "event-name";
        var name = RevealField(window, "/configurationManifest/metadata/name");
        name.GetLogicalDescendants().OfType<TextBox>().Single(control => control.IsEffectivelyVisible).Text = "qa-config";
        _currentStep = "event-settings";
        var settings = RevealField(window, "/configurationManifest/spec/instance/settings");
        _currentStep = "event-settings-value";
        var members = (ObjectFieldViewModel)settings.DataContext!;
        SetBoolean(settings, (BooleanFieldViewModel)members.Children.Single(field => field.Id == "modules.tech_enabled"), value: true);
        _currentStep = "event-tenants";
        var tenants = RevealField(window, "/configurationManifest/tenants");
        var rows = (ListFieldViewModel)Editors(shell).Single(field => field.EditorPath.ToPointer() == "/configurationManifest/tenants");
        for (int index = 0; index < count; index++)
        {
            _currentStep = "event-tenants-" + index.ToString(CultureInfo.InvariantCulture) + "-add";
            Console.WriteLine($"native-step:{_currentCheck}:{_currentStep}:validations={measurement.Count}");
            Click(CommandButton(tenants, rows.AddItemCommand));
            _currentStep = "event-tenants-" + index.ToString(CultureInfo.InvariantCulture) + "-layout";
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Console.WriteLine($"native-step:{_currentCheck}:{_currentStep}:validations={measurement.Count}");
            _currentStep = "event-tenants-" + index.ToString(CultureInfo.InvariantCulture) + "-identifier";
            Console.WriteLine($"native-step:{_currentCheck}:{_currentStep}:validations={measurement.Count}");
            var row = (ObjectFieldViewModel)rows.Items[index];
            var metadata = (ObjectFieldViewModel)row.Children.Single(field => field.Id == "metadata");
            var specification = (ObjectFieldViewModel)row.Children.Single(field => field.Id == "spec");
            row.IsExpanded = true;
            metadata.IsExpanded = true;
            specification.IsExpanded = true;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            Input<TextBox>(tenants, metadata.Children.Single(field => field.Id == "name")).Text = "tenant-" + index.ToString(CultureInfo.InvariantCulture);
            _currentStep = "event-tenants-" + index.ToString(CultureInfo.InvariantCulture) + "-display-name";
            Console.WriteLine($"native-step:{_currentCheck}:{_currentStep}:validations={measurement.Count}");
            Input<TextBox>(tenants, specification.Children.Single(field => field.Id == "displayName")).Text = "Tenant " + index.ToString(CultureInfo.InvariantCulture);
            foreach (string member in new[] { "settings", "documents", "legalDocuments" })
            {
                _currentStep = "event-tenants-" + index.ToString(CultureInfo.InvariantCulture) + "-supply-" + member;
                Console.WriteLine($"native-step:{_currentCheck}:{_currentStep}:validations={measurement.Count}");
                Click(CommandButton(window, specification.Children.Single(field => field.Id == member).SupplyCommand));
            }
        }
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        _currentStep = "event-prepare";
        Select(window, shell, "configuration-manifest");
        foreach (string id in shell.Publisher.SelectedArtifactIds.ToArray()) Include(window, id, selected: false);
        Include(window, "configuration-manifest", selected: true);
        window.GetNamedControl<TextBox>("OutputDirectory").Text = directory;
        window.GetNamedControl<TextBox>("FileName").Text = "event-" + count.ToString(CultureInfo.InvariantCulture) + ".json";
        await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        _currentStep = "event-save";
        await ActionAsync(window, shell, "SaveSelection", () => !shell.IsSaving && shell.Status.StartsWith("save-", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
        string output = Path.Combine(path1: directory, path2: "event-" + count.ToString(CultureInfo.InvariantCulture) + ".json");
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(output).ConfigureAwait(continueOnCapturedContext: true));
        _currentStep = "event-output";
        JsonElement actual = document.RootElement;
        Require(actual.GetProperty("$schema").GetString() == "https://schemas.islamu.org/event/configuration-manifest/v1alpha2/schema.json" &&
            actual.GetProperty("apiVersion").GetString() == "configuration.islamu.org/v1alpha2" &&
            actual.GetProperty("kind").GetString() == "ConfigurationManifest" &&
            actual.GetProperty("metadata").GetProperty("name").GetString() == "qa-config", "event-manifest-identity");
        JsonElement spec = actual.GetProperty("spec");
        Require(spec.GetProperty("instance").GetProperty("settings").GetProperty("modules.tech_enabled").GetBoolean() &&
            spec.GetProperty("tenants").GetArrayLength() == count, "event-manifest-count");
        int rowIndex = 0;
        foreach (JsonElement row in spec.GetProperty("tenants").EnumerateArray())
        {
            Require(row.GetProperty("metadata").GetProperty("name").GetString() == "tenant-" + rowIndex.ToString(CultureInfo.InvariantCulture) &&
                row.GetProperty("spec").GetProperty("displayName").GetString() == "Tenant " + rowIndex.ToString(CultureInfo.InvariantCulture), "event-tenant-values");
            foreach (string member in new[] { "settings", "documents", "legalDocuments" })
                Require(row.GetProperty("spec").GetProperty(member).ValueKind == JsonValueKind.Object, "event-required-objects");
            rowIndex++;
        }
        await PrepareBundleAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Publisher.CanSaveSelection && shell.Publisher.SelectedArtifactIds.SequenceEqual(["configuration-manifest"]), "event-active-outputs");
        Click(window.GetNamedControl<Button>("Cancel"));
    }

    private sealed class EventValidationMeasurement : IDisposable
    {
        private readonly ActivityListener _listener;
        private int _count;
        internal EventValidationMeasurement()
        {
            _listener = new()
            {
                ShouldListenTo = source => source.Name == "Configurator.Core.Preparation",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
                ActivityStarted = OnStarted
            };
            ActivitySource.AddActivityListener(_listener);
        }
        internal int Count => Volatile.Read(ref _count);
        private void OnStarted(Activity activity)
        {
            if (activity.OperationName != "ValidationCompleted" || Interlocked.Increment(ref _count) != 25) return;
            string frames = string.Join(" > ", new StackTrace(fNeedFileInfo: false).GetFrames().Take(36)
                .Select(frame => frame.GetMethod())
                .Where(method => method is not null)
                .Select(method => method!.DeclaringType?.FullName + "." + method.Name));
            Console.WriteLine("native-validation-stack:" + frames);
        }
        public void Dispose() => _listener.Dispose();
    }
}
