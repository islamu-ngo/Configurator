using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Configurator.BrowserQualification;

internal static class QualificationFixtures
{
    internal static byte[] BuildStandardDefinitionBytes()
    {
        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = "f1a20001-4ef0-4c80-9f10-000000000001",
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "synthetic.qualification.standard",
                ["name"] = "Synthetic Qualification Service",
                ["publisher"] = "islamu-synthetic"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["localization"] = new JsonObject
            {
                ["defaultLocale"] = "en",
                ["translations"] = new JsonObject
                {
                    ["ar"] = new JsonObject
                    {
                        ["direction"] = "rtl",
                        ["overrides"] = new JsonObject
                        {
                            ["/configuration/title"] = "\u0625\u0639\u062f\u0627\u062f \u0627\u0644\u062a\u0623\u0647\u064a\u0644",
                            ["/configuration/properties/serviceName/title"] = "\u0627\u0633\u0645 \u0627\u0644\u062e\u062f\u0645\u0629",
                            ["/configuration/properties/apiSecret/title"] = "\u0633\u0631 \u0627\u0644\u0648\u0627\u062c\u0647\u0629"
                        }
                    }
                }
            },
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "standard",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "core",
                        ["title"] = "Core settings",
                        ["pointers"] = new JsonArray("/serviceName", "/workerPort", "/logLevel", "/optionalNote", "/apiSecret", "/options", "/labels")
                    }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "standard",
                        ["title"] = "Standard",
                        ["sections"] = new JsonArray("core")
                    },
                    new JsonObject
                    {
                        ["id"] = "extended",
                        ["title"] = "Extended",
                        ["sections"] = new JsonArray("core")
                    }
                }
            },
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["title"] = "Qualification configuration",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("serviceName", "workerPort", "apiSecret"),
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = new JsonObject
                {
                    ["serviceName"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Service name",
                        ["minLength"] = 1,
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = "local-service"
                        }
                    },
                    ["workerPort"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["title"] = "Worker port",
                        ["minimum"] = 1024,
                        ["maximum"] = 65535,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = 8080
                        }
                    },
                    ["logLevel"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Log level",
                        ["enum"] = new JsonArray("info", "warn", "error"),
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["widget"] = "radio",
                            ["initialValue"] = "info"
                        }
                    },
                    ["optionalNote"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Optional note",
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        }
                    },
                    ["apiSecret"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "API secret",
                        ["minLength"] = 1,
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "secret",
                            ["detail"] = "basic",
                            ["secret"] = new JsonObject
                            {
                                ["kind"] = "password",
                                ["acquisition"] = "local"
                            }
                        }
                    },
                    ["options"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Options",
                        ["additionalProperties"] = false,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        },
                        ["properties"] = new JsonObject
                        {
                            ["db"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["title"] = "Database",
                                ["additionalProperties"] = false,
                                ["x-configurator"] = new JsonObject
                                {
                                    ["sensitivity"] = "public",
                                    ["detail"] = "basic"
                                },
                                ["properties"] = new JsonObject
                                {
                                    ["host"] = new JsonObject
                                    {
                                        ["type"] = "string",
                                        ["title"] = "Database host",
                                        ["minLength"] = 1,
                                        ["maxLength"] = 128,
                                        ["x-configurator"] = new JsonObject
                                        {
                                            ["sensitivity"] = "public",
                                            ["detail"] = "basic"
                                        }
                                    }
                                }
                            }
                        }
                    },
                    ["labels"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Labels",
                        ["additionalProperties"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["title"] = "Label value",
                            ["maxLength"] = 128,
                            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
                        },
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        }
                    }
                }
            },
            ["outputs"] = new JsonObject
            {
                ["app-config.json"] = new JsonObject
                {
                    ["id"] = "app-config",
                    ["title"] = "Application config",
                    ["format"] = "json"
                }
            }
        };

        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }

    internal static byte[] BuildImportConflictDefinitionBytes()
    {
        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = "f1a20003-4ef0-4c80-9f10-000000000003",
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "synthetic.qualification.import",
                ["name"] = "Synthetic Import Conflict Service",
                ["publisher"] = "islamu-synthetic"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "standard",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "core",
                        ["title"] = "Core settings",
                        ["pointers"] = new JsonArray("/serviceName", "/workerPort", "/options", "/labels")
                    }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "standard",
                        ["title"] = "Standard",
                        ["sections"] = new JsonArray("core")
                    }
                }
            },
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["title"] = "Import conflict configuration",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("serviceName", "workerPort"),
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = new JsonObject
                {
                    ["serviceName"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["title"] = "Service name",
                        ["minLength"] = 1,
                        ["maxLength"] = 128,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = "local-service"
                        }
                    },
                    ["workerPort"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["title"] = "Worker port",
                        ["minimum"] = 1024,
                        ["maximum"] = 65535,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic",
                            ["initialValue"] = 8080
                        }
                    },
                    ["options"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Options",
                        ["additionalProperties"] = false,
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        },
                        ["properties"] = new JsonObject
                        {
                            ["db"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["title"] = "Database",
                                ["additionalProperties"] = false,
                                ["x-configurator"] = new JsonObject
                                {
                                    ["sensitivity"] = "public",
                                    ["detail"] = "basic"
                                },
                                ["properties"] = new JsonObject
                                {
                                    ["host"] = new JsonObject
                                    {
                                        ["type"] = "string",
                                        ["title"] = "Database host",
                                        ["minLength"] = 1,
                                        ["maxLength"] = 128,
                                        ["x-configurator"] = new JsonObject
                                        {
                                            ["sensitivity"] = "public",
                                            ["detail"] = "basic"
                                        }
                                    }
                                }
                            }
                        }
                    },
                    ["labels"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["title"] = "Labels",
                        ["additionalProperties"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["title"] = "Label value",
                            ["maxLength"] = 128,
                            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
                        },
                        ["x-configurator"] = new JsonObject
                        {
                            ["sensitivity"] = "public",
                            ["detail"] = "basic"
                        }
                    }
                }
            },
            ["outputs"] = new JsonObject
            {
                ["app-config.json"] = new JsonObject
                {
                    ["id"] = "app-config",
                    ["title"] = "Application config",
                    ["format"] = "json"
                }
            }
        };

        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }

    internal static byte[] BuildScaleDefinitionBytes(int fieldCount)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        var section1Pointers = new JsonArray();
        var section2Pointers = new JsonArray();

        for (int index = 0; index < fieldCount; index++)
        {
            string name = "setting" + index.ToString("D3", CultureInfo.InvariantCulture);
            properties[name] = new JsonObject
            {
                ["type"] = "integer",
                ["title"] = "Scale setting " + index.ToString(CultureInfo.InvariantCulture),
                ["minimum"] = 0,
                ["maximum"] = 10000,
                ["x-configurator"] = new JsonObject
                {
                    ["sensitivity"] = "public",
                    ["detail"] = "basic",
                    ["initialValue"] = index
                }
            };
            required.Add(name);
            if (index < fieldCount / 2)
                section1Pointers.Add("/" + name);
            else
                section2Pointers.Add("/" + name);
        }

        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject
            {
                ["familyId"] = "f1a20002-4ef0-4c80-9f10-000000000002",
                ["revision"] = 1
            },
            ["project"] = new JsonObject
            {
                ["id"] = "synthetic.qualification.scale",
                ["name"] = "Synthetic Scale Service",
                ["publisher"] = "islamu-synthetic"
            },
            ["applicationVersions"] = new JsonArray("1.0"),
            ["presentation"] = new JsonObject
            {
                ["defaultJourney"] = "standard",
                ["navigation"] = "sections",
                ["sections"] = new JsonArray
                {
                    new JsonObject { ["id"] = "part1", ["title"] = "Part 1", ["pointers"] = section1Pointers },
                    new JsonObject { ["id"] = "part2", ["title"] = "Part 2", ["pointers"] = section2Pointers }
                },
                ["journeys"] = new JsonArray
                {
                    new JsonObject { ["id"] = "standard", ["title"] = "Standard", ["sections"] = new JsonArray("part1", "part2") }
                }
            },
            ["configuration"] = new JsonObject
            {
                ["type"] = "object",
                ["title"] = "Scale configuration",
                ["additionalProperties"] = false,
                ["required"] = required,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
                ["properties"] = properties
            },
            ["outputs"] = new JsonObject
            {
                ["scale-config.json"] = new JsonObject
                {
                    ["id"] = "scale-config",
                    ["title"] = "Scale config",
                    ["format"] = "json"
                }
            }
        };

        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }
}
