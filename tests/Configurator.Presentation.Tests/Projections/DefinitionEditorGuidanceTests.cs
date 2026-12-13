namespace Configurator.Presentation.Tests;

using Configurator.Core.Definitions;

internal sealed class DefinitionEditorGuidanceTests
{
    [Test]
    public async Task EditorGuidanceLocalizesDeclaredTitlesWithoutChangingLinkDestinations()
    {
        using var form = new DefinitionFormModel(DefinitionCodec.ParseJson("""
            {
              "schemaVersion":"0.0.1","profile":"bounded-v0.0.1",
              "familyId":"8c17aa76-0dd8-4209-af3a-3bd7a07aa06d","revision":1,
              "project":{"id":"editor-guidance","publisher":"example","name":"Editor Guidance"},
              "applicationVersions":["1.0.0"],"entryPoints":["setup"],"locales":["ar","en"],
              "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
                "/configuration/properties/endpoint/x-configurator/guidance/links/0/title":"دليل الإعداد"
              }}}},
              "configuration":{"type":"object","additionalProperties":false,
                "x-configurator":{"sensitivity":"public"},
                "properties":{"endpoint":{"type":"string","x-configurator":{
                  "sensitivity":"public","guidance":{"links":[
                    {"title":"Setup guide","url":"https://docs.example.invalid/setup"},
                    {"title":"Reference","url":"https://docs.example.invalid/reference"}
                  ]}
                }}}
              },
              "artifacts":[{"id":"config","fileName":"config.json","format":"json",
                "targetUpdateMode":"create","restartRequirement":"none","projection":{"op":"literal","value":{}}}],
              "requiredCapabilities":["projection.literal","schema.object","schema.string"]
            }
            """u8.ToArray()).Preparation);
        await Assert.That(form.SelectLocale("ar")).IsTrue();

        DefinitionEditorPresentation editor = form.GetEditorPresentation(["endpoint"])!;

        await Assert.That(editor.Links.Count).IsEqualTo(2);
        await Assert.That(editor.Links[0].Title).IsEqualTo("دليل الإعداد");
        await Assert.That(editor.Links[0].Url.OriginalString).IsEqualTo("https://docs.example.invalid/setup");
        await Assert.That(editor.Links[1].Title).IsEqualTo("Reference");
        await Assert.That(editor.Links[1].Url.OriginalString).IsEqualTo("https://docs.example.invalid/reference");
    }
}
