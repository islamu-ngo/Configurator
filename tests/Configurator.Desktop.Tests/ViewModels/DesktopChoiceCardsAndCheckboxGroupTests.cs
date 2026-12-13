namespace Configurator.Desktop.Tests;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.Views.Windows;

[NotInParallel]
internal sealed class DesktopChoiceCardsAndCheckboxGroupTests
{
    [Test]
    public async Task ChoiceCardsOmitSyntheticOptionAndUseNativeKeyboardSelection()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DefinitionSourceCodec.ParseJson(Source).CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            var mode = (EnumFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "mode");
            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 900 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                RadioButton[] choices = window.GetVisualDescendants().OfType<RadioButton>()
                    .Where(button => button.IsEffectivelyVisible && button.DataContext is EnumChoice)
                    .ToArray();
                var remote = choices.SingleOrDefault(button => (button.DataContext as EnumChoice)?.Label == "Remote");
                if (remote is not null)
                {
                    remote.Focus();
                    window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                }
                return (choices.Length, mode.SelectedIndex, mode.SelectedChoiceExplanation);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.Length).IsEqualTo(2);
        await Assert.That(observed.SelectedIndex).IsEqualTo(2);
        await Assert.That(observed.SelectedChoiceExplanation).IsEqualTo("Use a remote connection.");
    }

    [Test]
    public async Task CheckboxGroupKeyboardToggleAddsAndRemovesDistinctOptions()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DefinitionSourceCodec.ParseJson(Source).CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            var channels = (ListFieldViewModel)shell.Workspace.Fields.Single(field => field.Id == "channels");
            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 900 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                CheckBox? Find(string title) => window.GetVisualDescendants().OfType<CheckBox>()
                    .SingleOrDefault(box => box.IsEffectivelyVisible && Equals(objA: box.Content, objB: title));
                void Toggle(string title)
                {
                    if (Find(title) is not { } box) return;
                    box.Focus();
                    window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                    Dispatcher.UIThread.RunJobs();
                }

                Toggle("Email");
                Toggle("SMS");
                Toggle("Email");
                return (email: Find("Email")?.IsChecked, sms: Find("SMS")?.IsChecked, count: channels.Items.Count);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(observed.email).IsEqualTo(expected: false);
        await Assert.That(observed.sms).IsEqualTo(expected: true);
        await Assert.That(observed.count).IsEqualTo(1);
    }

    private static readonly ReadOnlyMemory<byte> Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"6af1a935-fc46-45eb-8975-a84d9d2dc22c","revision":1},
         "project":{"id":"desktop.widgets","name":"Desktop widgets","publisher":"Example"},
         "applicationVersions":["1.0"],"entryPoints":["setup"],
         "configuration":{"type":"object","additionalProperties":false,
           "x-configurator":{"sensitivity":"public"},
           "properties":{
             "mode":{"type":"string","enum":["local","remote"],
               "x-configurator":{"sensitivity":"public","widget":"choice-cards","choices":[
                 {"value":"local","label":"Local"},{"value":"remote","label":"Remote","explanation":"Use a remote connection."}]}},
             "channels":{"type":"array","uniqueItems":true,"maxItems":2,
               "items":{"type":"string","enum":["email","sms"],"x-configurator":{"sensitivity":"public",
                 "choices":[{"value":"email","label":"Email"},{"value":"sms","label":"SMS"}]}},
               "x-configurator":{"sensitivity":"public","widget":"checkbox-group"}}
           }},
         "outputs":{"config.json":{"format":"json"}}}
        """u8.ToArray();
}
