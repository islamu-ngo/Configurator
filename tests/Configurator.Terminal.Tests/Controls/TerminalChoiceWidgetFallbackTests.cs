namespace Configurator.Terminal.Tests;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal sealed class TerminalChoiceWidgetFallbackTests
{
    [Test]
    public async Task ConfirmingAnAlreadySelectedCheckboxOptionRemovesThatValue()
    {
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(Source).Preparation);
        var channel = new TerminalFieldEditor(form).Slots.Single(slot =>
            slot.Location.ToPointer() == "/channels");
        form.SetValue(channel.Location, JsonSerializer.SerializeToElement(SelectedChannels));
        DefinitionChoicePresentation email = TerminalFieldEditor.ChoicePresentations(channel)
            .Single(option => option.WireToken == "email");

        bool accepted = TerminalFieldEditor.SelectChoicePresentation(channel, email);

        await Assert.That(accepted).IsTrue();
        await Assert.That(TerminalFieldEditor.ItemCount(channel)).IsEqualTo(1);
        await Assert.That(TerminalFieldEditor.Read(channel)).IsEqualTo("sms");
    }

    [Test]
    public async Task TerminalFieldHelpIncludesAuthoredRelationshipGuidanceAfterChoosingACard()
    {
        using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(Source).Preparation);
        var mode = new TerminalFieldEditor(form).Slots.Single(slot =>
            slot.Location.ToPointer() == "/mode");
        DefinitionChoicePresentation card = TerminalFieldEditor.ChoicePresentations(mode)
            .Single(option => option.WireToken == "remote");
        await Assert.That(card.Explanation).IsEqualTo("Use a remote connection.");

        bool accepted = TerminalFieldEditor.SelectChoicePresentation(mode, card);

        await Assert.That(accepted).IsTrue();
        await Assert.That(mode.Help.Contains("Choose the local mode for this deployment.", StringComparison.Ordinal))
            .IsTrue();
    }

    private static readonly string[] SelectedChannels = ["email", "sms"];

    private static readonly ReadOnlyMemory<byte> Source = """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"6af1a935-fc46-45eb-8975-a84d9d2dc22c","revision":1},
         "project":{"id":"terminal.widgets","name":"Terminal widgets","publisher":"Example"},
         "applicationVersions":["1.0"],"entryPoints":["setup"],
         "configuration":{"type":"object","additionalProperties":false,
           "x-configurator":{"sensitivity":"public","constraints":[
             {"id":"prefer-local","severity":"warning","targets":["/mode"],
              "assert":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"local"},
              "message":"Choose the local mode for this deployment."}]},
           "properties":{
             "mode":{"type":"string","enum":["local","remote"],
               "x-configurator":{"sensitivity":"public","widget":"choice-cards","choices":[
                 {"value":"local","label":"Local"},{"value":"remote","label":"Remote","explanation":"Use a remote connection."}]}},
             "channels":{"type":"array","uniqueItems":true,"maxItems":2,
               "items":{"type":"string","enum":["email","sms"],"x-configurator":{"sensitivity":"public"}},
               "x-configurator":{"sensitivity":"public","widget":"checkbox-group"}}
           }},
         "outputs":{"config.json":{"format":"json"}}}
        """u8.ToArray();
}
