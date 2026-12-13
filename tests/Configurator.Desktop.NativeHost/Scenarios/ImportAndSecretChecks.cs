namespace Configurator.Desktop.NativeHost;

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task ImportComparisonAsync(MainWindow window, DesktopShellViewModel shell,
        string directory, string definitionPath)
    {
        await LoadAsync(window, shell, definitionPath, success: true).ConfigureAwait(continueOnCapturedContext: true);
        ArtifactPublisherViewModel publisher = shell.Publisher;
        DesktopImportReviewViewModel review = shell.ImportReview;
        var form = shell.Workspace.Form!;
        Require(window.GetNamedControl<ComboBox>("ImportPurpose").SelectedIndex == 0, "comparison-not-default");
        Select(window, shell, "config");
        window.GetNamedControl<ComboBox>("Artifact").SelectedItem = publisher.Artifacts.Single(item => item.Id == "config");
        TextBox name = Input<TextBox>(window, "Service name");
        name.Text = "Current native work";
        await PrepareAsync(window, shell).ConfigureAwait(continueOnCapturedContext: true);
        var preparation = publisher.Preparation;
        long revision = form.InputRevision;
        string path = Path.Combine(path1: directory, path2: "comparison.json");
        await File.WriteAllTextAsync(path: path, contents: """{"name":"Imported candidate"}""").ConfigureAwait(continueOnCapturedContext: true);
        window.GetNamedControl<TextBox>("ExistingFilePath").Text = path;
        await ActionAsync(window, shell, "Import", () => review.HasImportComparison).ConfigureAwait(continueOnCapturedContext: true);
        Require(form.InputRevision == revision && name.Text == "Current native work" &&
            ReferenceEquals(objA: preparation, objB: publisher.Preparation) && publisher.CanSave,
            "comparison-mutated-current-work");
        Require(!review.CanFillImportFields && !await review.FillImportFieldsAsync().ConfigureAwait(continueOnCapturedContext: true), "comparison-overwrote-conflict");

        await File.WriteAllTextAsync(path: path, contents: """{"name":7}""").ConfigureAwait(continueOnCapturedContext: true);
        await ActionAsync(window, shell, "Import", () => review.HasImportComparison && !shell.IsBusy).ConfigureAwait(continueOnCapturedContext: true);
        ImportFindingViewModel finding = review.ImportFindings.First(item => item.CanExplain);
        Click(CommandButton(window, finding.ExplainCommand));
        Require(review.ImportExplanation.Length > 0 && form.InputRevision == revision &&
            name.Text == "Current native work" && ReferenceEquals(objA: preparation, objB: publisher.Preparation),
            "comparison-schema-mutated-workspace");
        Require(!review.CanFillImportFields, "invalid-comparison-adoptable");
        await CaptureAsync(window, "import-comparison").ConfigureAwait(continueOnCapturedContext: true);

        TextBox age = Input<TextBox>(window, "Owner age");
        age.Text = "invalid-native-draft";
        long draftRevision = form.InputRevision;
        await File.WriteAllTextAsync(path: path, contents: """{"name":"Imported candidate"}""").ConfigureAwait(continueOnCapturedContext: true);
        await ActionAsync(window, shell, "Import", () => review.HasImportComparison && !shell.IsBusy).ConfigureAwait(continueOnCapturedContext: true);
        Require(age.Text == "invalid-native-draft" && form.InputRevision == draftRevision,
            "comparison-committed-draft");
        shell.Navigation.Layout.ConfigureCommand.Execute(null);
        window.UpdateLayout();
        Click(CommandButton(window, ((FieldViewModel)age.DataContext!).ResetCommand));
        Click(CommandButton(window, shell.Workspace.Fields.Single(field => field.Id == "name").ResetCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        await ActionAsync(window, shell, "Import", () => review.HasImportComparison && !shell.IsBusy).ConfigureAwait(continueOnCapturedContext: true);
        Require(review.CanFillImportFields, "comparison-pristine-adoption-unavailable:" + form.ImportAutofillCode);
        Click(CommandButton(window, review.FillImportFieldsCommand));
        await review.FillImportFieldsCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(form.Snapshot().Values["name"].GetString() == "Imported candidate" &&
            !review.HasImportComparison && publisher.Preparation is null,
            "comparison-deliberate-adoption-failed");
    }

    private static async Task SecretControlsAsync(MainWindow window, DesktopShellViewModel shell)
    {
        byte[] definition = DefinitionSourceCodec.ParseJson("""
            {
              "$schema":"urn:islamu:configurator:authoring:v0.0.1",
              "identity":{"familyId":"63895608-e6ed-43a5-884c-62bdd1f00913","revision":1},
              "project":{"id":"example.native-secrets","name":"Native secret controls","publisher":"example"},
              "applicationVersions":["1.0"],
              "configuration":{"type":"object","additionalProperties":false,"required":["password"],
                "x-configurator":{"sensitivity":"public"},"properties":{
                  "password":{"type":"string","title":"Synthetic password","minLength":16,"maxLength":64,
                    "x-configurator":{"detail":"basic","secret":{"kind":"password","acquisition":"local",
                      "constraints":{"characterSet":"ascii-printable","allowWhitespace":false,
                        "minLowercase":1,"minUppercase":1,"minDigits":1,"minSymbols":1},
                      "generation":{"length":32}}}},
                  "digest":{"type":"string","title":"Synthetic digest",
                    "x-configurator":{"detail":"basic","secret":{"kind":"digest","acquisition":"local",
                      "algorithm":"SHA256","encoding":"hex","generation":{"input":"generated",
                        "password":{"kind":"password","acquisition":"local","generation":{"length":32}}}}}},
                  "privateKey":{"type":"string","title":"Synthetic private key",
                    "x-configurator":{"detail":"basic","secret":{"kind":"private-key","acquisition":"local",
                      "algorithm":"ES256","encoding":"pkcs8-pem","generation":{}}}}}},
              "outputs":{"config.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"process"}}
            }
            """u8.ToArray()).CanonicalBytes.ToArray();
        Require(await AdmitNextFixtureAsync(shell, definition).ConfigureAwait(continueOnCapturedContext: true), "secret-definition");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var field = (StringFieldViewModel)shell.Workspace.Fields.Single(item => item.Id == "password");
        TextBox input = Input<TextBox>(window, "Synthetic password");
        Require(input.PasswordChar != '\0', "secret-default-unmasked");
        input.Text = "short";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!shell.Workspace.Validate() && field.HasError, "secret-invalid-ready");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(input.IsFocused, "secret-correction-focus");
        Click(CommandButton(window, field.GenerateCommand));
        await field.GenerateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(input.Text is { Length: 32 } && !field.HasError && shell.Workspace.Validate(), "secret-generation-invalid");
        Require(input.PasswordChar != '\0', "secret-generation-unmasked");
        Click(CommandButton(window, field.RevealCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(input.PasswordChar == '\0', "secret-reveal-failed");
        Click(CommandButton(window, field.RevealCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(input.PasswordChar != '\0', "secret-hide-failed");
        var clipboard = window.Clipboard ?? throw new QualificationException("secret-clipboard-unavailable");
        try
        {
            Click(CommandButton(window, field.CopyCommand));
            await field.CopyCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Require(await clipboard.TryGetTextAsync().ConfigureAwait(continueOnCapturedContext: true) == input.Text, "secret-explicit-copy-failed");
        }
        finally { await clipboard.ClearAsync().ConfigureAwait(continueOnCapturedContext: true); }
        Click(CommandButton(window, field.RevealCommand));
        input.Text = "another-short";
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(input.PasswordChar != '\0' && field.HasError, "secret-edit-retained-reveal");
        Require(!field.ErrorText.Contains("another-short", StringComparison.Ordinal), "secret-diagnostic-value");
        Click(CommandButton(window, field.GenerateCommand));
        await field.GenerateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!field.HasError && shell.Workspace.Validate(), "secret-correction-failed");
        var digest = (StringFieldViewModel)shell.Workspace.Fields.Single(item => item.Id == "digest");
        Click(CommandButton(window, digest.GenerateCommand));
        await digest.GenerateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(digest.HasGeneratedPassword && digest.GeneratedPassword.Length == 32 && digest.Text.Length == 64,
            "secret-derived-result-missing");
        TextBox original = window.GetLogicalDescendants().OfType<TextBox>()
            .Single(control => ReferenceEquals(objA: control.DataContext, objB: digest) && control.IsReadOnly);
        Require(original.PasswordChar != '\0', "secret-original-unmasked");
        await CaptureAsync(window, "secret-generated").ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            Click(CommandButton(window, digest.CopyGeneratedPasswordCommand));
            await digest.CopyGeneratedPasswordCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Require(await clipboard.TryGetTextAsync().ConfigureAwait(continueOnCapturedContext: true) == digest.GeneratedPassword, "secret-original-copy-failed");
            Click(CommandButton(window, digest.CopyCommand));
            await digest.CopyCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Require(await clipboard.TryGetTextAsync().ConfigureAwait(continueOnCapturedContext: true) == digest.Text, "secret-digest-copy-failed");
        }
        finally { await clipboard.ClearAsync().ConfigureAwait(continueOnCapturedContext: true); }
        Click(CommandButton(window, digest.DismissSecretResultCommand));
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!digest.HasGeneratedPassword && original.Text is { Length: 0 } && digest.Text.Length == 64,
            "secret-original-dismissal-failed");
        var key = (StringFieldViewModel)shell.Workspace.Fields.Single(item => item.Id == "privateKey");
        Click(CommandButton(window, key.GenerateCommand));
        await key.GenerateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(key.OperationStatus == "secret-generated", "secret-pem-operation-" + key.OperationStatus);
        TextBox keyInput = Input<TextBox>(window, "Synthetic private key");
        string generatedPem = key.Text;
        Require(keyInput.AcceptsReturn, "secret-pem-editor-not-multiline");
        Require(generatedPem.Contains('\n', StringComparison.Ordinal), "secret-pem-value-not-multiline");
        try
        {
            Click(CommandButton(window, key.CopyCommand));
            await key.CopyCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
            Require(await clipboard.TryGetTextAsync().ConfigureAwait(continueOnCapturedContext: true) == generatedPem, "secret-pem-copy-changed");
            keyInput.Text = string.Empty;
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
            var pasted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Pasted(object? sender, TextChangedEventArgs args) => pasted.TrySetResult();
            keyInput.TextChanged += Pasted;
            try
            {
                keyInput.Paste();
                await pasted.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
                Require(key.Text == generatedPem && !key.HasError, "secret-pem-paste-changed");
            }
            finally { keyInput.TextChanged -= Pasted; }
        }
        finally { await clipboard.ClearAsync().ConfigureAwait(continueOnCapturedContext: true); }
        // The UI dispatcher cannot resume generation's first yield until this edit is complete.
        Click(CommandButton(window, field.GenerateCommand));
        input.Text = "synthetic-edited-during-generation";
        await field.GenerateCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(input.Text == "synthetic-edited-during-generation" && field.OperationStatus == "secret-stale",
            "secret-stale-overwrote-edit");
    }
}
