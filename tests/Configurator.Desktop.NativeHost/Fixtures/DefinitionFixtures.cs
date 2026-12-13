namespace Configurator.Desktop.NativeHost;

using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal static partial class Program
{
    private static byte[] NativeDefinition() => DefinitionSourceCodec.ParseJson(NativeSource()).CanonicalBytes.ToArray();

    private static byte[] NativeSource() => """
        {
          "$schema":"urn:islamu:configurator:authoring:v0.0.1",
          "identity":{"familyId":"8508c82b-2f4a-42b5-af54-0e48c8c89a6e","revision":1},
          "project":{"id":"example.native-qualification","name":"Native qualification fixture","publisher":"example"},
          "applicationVersions":["1.0"],"entryPoints":["setup"],
          "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}},
          "configuration":{"type":"object","additionalProperties":false,"required":["name"],
            "x-configurator":{"sensitivity":"public"},"properties":{
              "name":{"type":"string","title":"Service name","default":"Descriptive only",
                "x-configurator":{"initialValue":"Example service","sensitivity":"public","detail":"basic"}},
              "mode":{"type":"string","title":"Mode","enum":["local","remote"],
                "description":"Remote mode enables the port.",
                "x-configurator":{"initialValue":"local","sensitivity":"public","detail":"standard"}},
              "port":{"type":"integer","title":"Port","minimum":1,"maximum":65535,
                "x-configurator":{"initialValue":443,"sensitivity":"public","detail":"standard",
                  "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"remote"}}},
              "owner":{"type":"object","title":"Owner","additionalProperties":false,
                "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
                  "name":{"type":"string","title":"Owner name","x-configurator":{"sensitivity":"sensitive","detail":"standard"}},
                  "age":{"type":"integer","title":"Owner age","x-configurator":{"sensitivity":"public","detail":"standard"}}}},
              "hosts":{"type":"array","title":"Hosts","maxItems":3,
                "items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                "x-configurator":{"sensitivity":"public","detail":"standard"}},
              "note":{"type":"string","title":"Advanced note","maxLength":8,
                "x-configurator":{"sensitivity":"public","detail":"advanced"}}
            },
            "if":{"properties":{"mode":{"const":"remote"}},"required":["mode"]},"then":{"required":["port"]}},
          "outputs":{
            "service.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"process",
              "bindings":{"/name":{"scope":"root","path":"/name"},"/owner":{"scope":"root","path":"/owner"},
                "/hosts":{"scope":"root","path":"/hosts"}}},
            "service.env":{"id":"environment","format":"dotenv","surface":"process-environment","environmentDialect":"docker-run","targetUpdateMode":"create","restartRequirement":"process",
              "bindings":{"NAME":{"scope":"root","path":"/name"}}},
            "service.yaml":{"id":"yaml","format":"yaml","targetUpdateMode":"replace","restartRequirement":"none",
              "bindings":{"/name":{"scope":"root","path":"/name"}}},
            "remote.json":{"id":"remote","format":"json","targetUpdateMode":"create","restartRequirement":"none",
              "projection":{"op":"object","when":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"remote"},
                "members":{"port":{"op":"copy","reference":{"scope":"root","path":"/port"}}}}}
          }
        }
        """u8.ToArray();

    private static byte[] EditingDefinition() => DefinitionSourceCodec.ParseJson(EditingSource()).CanonicalBytes.ToArray();

    private static byte[] EditingSource() => """
        {
          "$schema":"urn:islamu:configurator:authoring:v0.0.1",
          "identity":{"familyId":"8508c82b-2f4a-42b5-af54-0e48c8c89a6e","revision":2},
          "project":{"id":"example.native-editing","name":"Native structured editing","publisher":"example"},
          "applicationVersions":["1.0"],
          "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
            "empty.object":{"title":"Empty object","type":"object","additionalProperties":false,"properties":{},
              "x-configurator":{"sensitivity":"public","detail":"basic"}},
            "empty.list":{"title":"Empty list","type":"array","maxItems":0,
              "items":{"type":"string","x-configurator":{"sensitivity":"public"}},
              "x-configurator":{"sensitivity":"public","detail":"basic"}},
            "rows.part":{"title":"Rows","type":"array",
              "x-configurator":{"sensitivity":"public","detail":"basic",
                "initialValue":[{"count.part":1,"note.part":"first"},{"count.part":2,"note.part":"second"}]},
              "items":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
                "count.part":{"title":"Count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}},
                "note.part":{"title":"Note","type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}},
            "named":{"title":"Named values","type":"object","maxProperties":2,"required":["caption"],
              "properties":{"caption":{"type":"string","title":"Fixed caption","minLength":1,
                "x-configurator":{"sensitivity":"public","detail":"basic"}}},
              "additionalProperties":{"type":"integer","minimum":1,"x-configurator":{"sensitivity":"public","detail":"basic"}},
              "x-configurator":{"sensitivity":"public","detail":"basic"}},
            "provider":{"title":"Provider","type":"object","x-configurator":{"sensitivity":"public","detail":"basic"},"oneOf":[
              {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
                "kind":{"type":"string","const":"first","x-configurator":{"sensitivity":"public","detail":"basic"}},
                "count":{"title":"Branch count","type":"integer","x-configurator":{"sensitivity":"public","detail":"basic"}}}},
              {"type":"object","additionalProperties":false,"required":["kind"],"x-configurator":{"sensitivity":"public"},"properties":{
                "kind":{"type":"string","const":"second","x-configurator":{"sensitivity":"public","detail":"basic"}},
                "other":{"type":"string","x-configurator":{"sensitivity":"public","detail":"basic"}}}}]},
            "choice":{"title":"Choice","type":["integer","null"],"enum":[1,2,null],"default":2,
              "x-configurator":{"sensitivity":"public","detail":"basic","initialValue":1,"suggestedValue":2,
                "choices":[{"value":1,"label":"Equal"},{"value":2,"label":"Equal"},{"value":null,"label":"Null"}]}}
          }},
          "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
            "/configuration/properties/choice/x-configurator/choices/0/label":"Translated equal",
            "/configuration/properties/choice/x-configurator/choices/1/label":"Translated equal"}}}},
          "outputs":{"config.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"process"}}
        }
        """u8.ToArray();
}
