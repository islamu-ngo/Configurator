using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

/// <summary>
/// Specifies the asserted-by-default domain formats and the sensitivity floors of non-value field metadata.
/// Expected verdicts come from the cited grammars (RFC 1123, RFC 4291, RFC 3986, RFC 5646, SemVer 2.0.0,
/// RFC 3339 Appendix A, the OCI distribution reference grammar and POSIX cron), not from the implementation.
/// </summary>
internal sealed class DefinitionFormatValidatorTests
{
    private const string FamilyId = "8a3c3d62-71d4-4f43-9d0e-6a6f4a1f7b21";

    [Test]
    [Arguments("hostname", "api.example.org")]
    [Arguments("hostname", "localhost")]
    [Arguments("hostname", "a-b.example.")]
    [Arguments("ipv4", "192.168.0.1")]
    [Arguments("ipv4", "0.0.0.0")]
    [Arguments("ipv6", "::1")]
    [Arguments("ipv6", "2001:db8::8a2e:370:7334")]
    [Arguments("ipv6", "::ffff:192.0.2.128")]
    [Arguments("ip-address", "10.0.0.1")]
    [Arguments("ip-address", "fe80::1")]
    [Arguments("cidr", "0.0.0.0/0")]
    [Arguments("cidr", "10.0.0.0/8")]
    [Arguments("cidr", "2001:db8::/32")]
    [Arguments("uri", "urn:isbn:0451450523")]
    [Arguments("uri", "mailto:ops@example.org")]
    [Arguments("uri", "https://example.org/a?b=c#d")]
    [Arguments("http-url", "http://localhost:8080/health")]
    [Arguments("http-url", "https://[::1]:8443/")]
    [Arguments("https-url", "https://example.org")]
    [Arguments("https-url", "https://example.org:443/path?q=1")]
    [Arguments("origin", "https://example.org")]
    [Arguments("origin", "http://localhost:5000")]
    [Arguments("email-address", "first.last@example.org")]
    [Arguments("slug", "event-2026")]
    [Arguments("slug", "a")]
    [Arguments("env-key", "PUBLIC_BASE_URL")]
    [Arguments("env-key", "_private")]
    [Arguments("bcp47-language-tag", "en")]
    [Arguments("bcp47-language-tag", "ar-EG")]
    [Arguments("bcp47-language-tag", "zh-Hant-TW")]
    [Arguments("bcp47-language-tag", "es-419")]
    [Arguments("iso3166-alpha2", "BE")]
    [Arguments("iso-date", "0001-01-01")]
    [Arguments("iso-date", "9999-12-31")]
    [Arguments("iso-date", "1600-02-29")]
    [Arguments("iso-datetime", "2000-02-29T00:00:00Z")]
    [Arguments("iso-datetime", "0001-01-01T00:00:00.1+23:59")]
    [Arguments("iso-datetime", "9999-12-31T23:59:59.123456789-23:59")]
    [Arguments("iso-datetime", "2024-06-07T08:09:10-00:00")]
    [Arguments("iana-timezone", "Asia/Kathmandu")]
    [Arguments("iana-timezone", "US/Eastern")]
    [Arguments("iana-timezone", "Etc/GMT+5")]
    [Arguments("iana-timezone", "UTC")]
    [Arguments("uuid", "69cdb122-41d2-4fab-9b82-7929a889c726")]
    [Arguments("semver", "1.2.3")]
    [Arguments("semver", "1.0.0-alpha.1+build.5")]
    [Arguments("semver", "0.0.1")]
    [Arguments("duration", "P1D")]
    [Arguments("duration", "PT30S")]
    [Arguments("duration", "P1Y2M3DT4H5M6S")]
    [Arguments("duration", "P2W")]
    [Arguments("byte-size", "512MiB")]
    [Arguments("byte-size", "1.5GB")]
    [Arguments("byte-size", "1024")]
    [Arguments("unix-path", "/var/lib/app")]
    [Arguments("unix-path", "/")]
    [Arguments("unix-path", "/srv/data/")]
    [Arguments("relative-path", "config/app.json")]
    [Arguments("relative-path", "./data")]
    [Arguments("oci-image", "nginx")]
    [Arguments("oci-image", "ghcr.io/islamu/event-api:1.2.3")]
    [Arguments("oci-image", "localhost:5000/team/app@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [Arguments("sha256-hex", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [Arguments("cron-5", "*/15 * * * *")]
    [Arguments("cron-5", "0 3 * * MON-FRI")]
    [Arguments("cron-5", "5,10 0-6/2 1 JAN,jul 0")]
    public async Task ValidValuesSatisfyTheirFormat(string format, string value)
    {
        await Assert.That(DefinitionFormatValidator.IsValid(format: format, value: value)).IsTrue();
    }

    [Test]
    [Arguments("hostname", "-bad.example")]
    [Arguments("hostname", "bad..example")]
    [Arguments("hostname", "under_score.example")]
    [Arguments("ipv4", "256.0.0.1")]
    [Arguments("ipv4", "01.2.3.4")]
    [Arguments("ipv4", "1.2.3")]
    [Arguments("ipv6", "1::2::3")]
    [Arguments("ipv6", "12345::")]
    [Arguments("ipv6", "1:2:3:4:5:6:7:8:9")]
    [Arguments("ip-address", "example.org")]
    [Arguments("cidr", "10.0.0.0/33")]
    [Arguments("cidr", "10.0.0.0")]
    [Arguments("cidr", "::/129")]
    [Arguments("uri", "relative/path")]
    [Arguments("uri", "https://exa mple.org")]
    [Arguments("http-url", "ftp://example.org")]
    [Arguments("http-url", "https://user:pass@example.org")]
    [Arguments("https-url", "http://plain.example")]
    [Arguments("https-url", "https://")]
    [Arguments("origin", "https://example.org/")]
    [Arguments("origin", "https://example.org/path")]
    [Arguments("origin", "https://example.org:70000")]
    [Arguments("email-address", "no-at-sign.example.org")]
    [Arguments("email-address", ".lead@example.org")]
    [Arguments("slug", "Bad_Slug!")]
    [Arguments("slug", "trailing-")]
    [Arguments("slug", "double--dash")]
    [Arguments("env-key", "1STARTS_WITH_DIGIT")]
    [Arguments("env-key", "HAS-DASH")]
    [Arguments("bcp47-language-tag", "e")]
    [Arguments("bcp47-language-tag", "en--US")]
    [Arguments("bcp47-language-tag", "toolongsubtag")]
    [Arguments("iso3166-alpha2", "be")]
    [Arguments("iso3166-alpha2", "BEL")]
    [Arguments("iso-date", "0000-01-01")]
    [Arguments("iso-date", "10000-01-01")]
    [Arguments("iso-date", "1700-02-29")]
    [Arguments("iso-date", "2023-02-29")]
    [Arguments("iso-date", "2024-04-31")]
    [Arguments("iso-date", "2024-00-01")]
    [Arguments("iso-date", "2024-01-00")]
    [Arguments("iso-date", "2024-13-01")]
    [Arguments("iso-date", "2024-1-01")]
    [Arguments("iso-date", "٢٠٢٤-٠٢-٢٩")]
    [Arguments("iso-date", "2024-02-29\n")]
    [Arguments("iso-datetime", "1900-02-29T00:00:00Z")]
    [Arguments("iso-datetime", "2024-01-01t00:00:00Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00z")]
    [Arguments("iso-datetime", "2024-01-01 00:00:00Z")]
    [Arguments("iso-datetime", "2024-01-01T24:00:00Z")]
    [Arguments("iso-datetime", "2024-01-01T00:60:00Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:60Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00.Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00.1234567890Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00,1Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00.１Z")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00+2400")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00-24:00")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00+00:60")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00+٠١:٠٠")]
    [Arguments("iso-datetime", "2024-01-01T00:00:00Z ")]
    [Arguments("iana-timezone", "america/New_York")]
    [Arguments("iana-timezone", "Eastern Standard Time")]
    [Arguments("iana-timezone", "America/Not_A_Zone")]
    [Arguments("iana-timezone", "UTC ")]
    [Arguments("uuid", "69cdb12241d24fab9b827929a889c726")]
    [Arguments("semver", "01.2.3")]
    [Arguments("semver", "v1.2.3")]
    [Arguments("semver", "1.2")]
    [Arguments("semver", "1.2.3-01")]
    [Arguments("duration", "30s")]
    [Arguments("duration", "P")]
    [Arguments("duration", "PT")]
    [Arguments("duration", "P1W2D")]
    [Arguments("byte-size", "12 parsecs")]
    [Arguments("byte-size", "-5MB")]
    [Arguments("byte-size", "MB")]
    [Arguments("unix-path", "relative/path")]
    [Arguments("unix-path", "/etc/../passwd")]
    [Arguments("unix-path", "/double//slash")]
    [Arguments("relative-path", "../../etc/passwd")]
    [Arguments("relative-path", "/absolute")]
    [Arguments("relative-path", "a/../b")]
    [Arguments("oci-image", "UPPER/case")]
    [Arguments("oci-image", "app:")]
    [Arguments("oci-image", "app@sha256:short")]
    [Arguments("sha256-hex", "0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [Arguments("sha256-hex", "abc")]
    [Arguments("cron-5", "* * * *")]
    [Arguments("cron-5", "60 * * * *")]
    [Arguments("cron-5", "@daily")]
    [Arguments("cron-5", "*/0 * * * *")]
    public async Task InvalidValuesFailTheirFormat(string format, string value)
    {
        await Assert.That(DefinitionFormatValidator.IsValid(format: format, value: value)).IsFalse();
    }

    [Test]
    public async Task EveryAssertedFormatIsRegistered()
    {
        string[] expected =
        [
            "bcp47-language-tag", "byte-size", "cidr", "cron-5", "duration", "email-address", "env-key",
            "hostname", "http-url", "https-url", "iana-timezone", "ip-address", "ipv4", "ipv6",
            "iso-date", "iso-datetime", "iso3166-alpha2", "oci-image",
            "origin", "relative-path", "semver", "sha256-hex", "slug", "unix-path", "uri", "uuid"
        ];
        await Assert.That(DefinitionFormatValidator.Formats.Order(StringComparer.Ordinal).ToArray())
            .IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task PathologicalNearMissInputsCompleteInLinearTime()
    {
        string[] samples =
        [
            new string('a', 65535) + "!", string.Concat(Enumerable.Repeat("a.", 32767)) + "-",
            string.Concat(Enumerable.Repeat("1:", 32767)) + "x", "P" + new string('9', 65534) + "X",
            "/" + string.Concat(Enumerable.Repeat("a/", 32766)) + "..", string.Concat(Enumerable.Repeat("a-", 32767)) + "-",
            "https://" + new string('a', 65520) + ".", string.Concat(Enumerable.Repeat("1,", 32767)) + " * * * *"
        ];
        var clock = Stopwatch.StartNew();
        foreach (string format in DefinitionFormatValidator.Formats)
            foreach (string sample in samples)
                _ = DefinitionFormatValidator.IsValid(format: format, value: sample);
        clock.Stop();
        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task KnownFormatsValidateAnswersAutomaticallyWithValueFreeDiagnostics()
    {
        Definition definition = Compile(Field("""{"type":"string","format":"https-url","x-configurator":{"sensitivity":"public"}}"""));
        const string invalid = "http://plain.example";
        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, Answers("""{"endpoint":"http://plain.example"}"""));
        DefinitionValidationResult valid = DefinitionValidator.Validate(definition.Preparation, Answers("""{"endpoint":"https://plain.example"}"""));

        await Assert.That(result.Diagnostics.Select(diagnostic => diagnostic.Code)).Contains("format-invalid");
        await Assert.That(string.Join("|", result.Diagnostics.Select(diagnostic => diagnostic.ToString()))).DoesNotContain(invalid);
        await Assert.That(valid.Diagnostics.Any(diagnostic => diagnostic.Code == "format-invalid")).IsFalse();
    }

    [Test]
    [Arguments("iso-date", "schema.isoDate", "2024-02-29", "2023-02-29")]
    [Arguments("iso-datetime", "schema.isoDateTime", "2024-02-29T00:00:00Z", "2024-02-29T00:00:00z")]
    [Arguments("iana-timezone", "schema.ianaTimezone", "Etc/UTC", "etc/utc")]
    public async Task CompiledAndDirectCalendarFormatsRequireExactCapabilities(string format, string capability, string valid, string invalid)
    {
        string source = Field($$"""{"type":"string","format":"{{format}}"}""");
        Definition compiled = Compile(source);
        Definition direct = DefinitionCodec.ParseJson(compiled.CanonicalBytes);
        foreach (Definition definition in new[] { compiled, direct })
        {
            await Assert.That(definition.Preparation.RequiredCapabilities).Contains(capability);
            await Assert.That(Validate(definition, valid).IsReady).IsTrue();
            await Assert.That(Validate(definition, invalid).Diagnostics.Select(item => item.Code)).Contains("format-invalid");
        }

        JsonObject runtime = JsonNode.Parse(compiled.CanonicalBytes.Span)!.AsObject();
        JsonArray capabilities = runtime["requiredCapabilities"]!.AsArray();
        int index = capabilities.Select(item => item!.GetValue<string>()).ToList().IndexOf(capability);
        capabilities.RemoveAt(index);
        await Assert.That(Failure(() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString()))))
            .IsEqualTo("capabilities-invalid");
        runtime["configuration"]!["properties"]!["endpoint"]!["format"] = "future-annotation";
        Definition unknown = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString()));
        await Assert.That(Validate(unknown, invalid).IsReady).IsTrue();
        await Assert.That(Failure(() => Compile(source.Replace(oldValue: format, newValue: "future-annotation", StringComparison.Ordinal))))
            .IsEqualTo("format-unsupported");

        static DefinitionValidationResult Validate(Definition definition, string value) =>
            DefinitionValidator.Validate(definition.Preparation, Answers(new JsonObject { ["endpoint"] = value }.ToJsonString()));
    }

    [Test]
    [Arguments("uri", """{"allowedSchemes":["Ftp","file"],"noTrailingSlash":true}""", "FTP://ftp.example:21/a%2F?q=/#/", true)]
    [Arguments("uri", """{"allowedSchemes":["ftp"],"noTrailingSlash":true}""", "ftp://[::1]:65535?x=/", true)]
    [Arguments("uri", """{"allowedSchemes":["ftp"]}""", "ftp://[::1]:65536/x", false)]
    [Arguments("uri", """{"allowedSchemes":["ftp"]}""", "ftp://%65xample.test/x", false)]
    [Arguments("uri", """{"allowedSchemes":["ftp"]}""", "ftp://user@example.test/x", false)]
    [Arguments("uri", """{"allowedSchemes":["ftp"]}""", "ftp://:21/x", false)]
    [Arguments("uri", """{"allowedSchemes":["id"],"allowNoHost":true}""", "ID:part", true)]
    [Arguments("uri", """{"allowedSchemes":["file"],"allowNoHost":true}""", "file:///local/item", true)]
    [Arguments("uri", """{"allowedSchemes":["file"],"allowNoHost":true,"noTrailingSlash":true}""", "file:///local/?x=ok", false)]
    [Arguments("uri", """{"allowedSchemes":["file"]}""", "file:///local/item", false)]
    [Arguments("uri", """{"allowedSchemes":["urn"],"allowNoHost":false}""", "urn:sample", false)]
    [Arguments("uri", """{"allowedSchemes":["urn"],"allowNoHost":true}""", "mailto:ops@example.test", false)]
    [Arguments("uri", """{"allowedSchemes":["https"],"allowNoHost":true}""", "https:///no-host", false)]
    [Arguments("uri", """{"allowedSchemes":["ws"],"allowNoHost":true}""", "WS:///no-host", false)]
    [Arguments("uri", """{"allowedSchemes":["wss"],"allowNoHost":true}""", "wss:socket", false)]
    [Arguments("uri", """{"allowedSchemes":["ftp"],"allowNoHost":true}""", "ftp://?q=1", false)]
    [Arguments("uri", """{"allowedSchemes":["ws","wss","ftp"],"allowNoHost":true}""", "WSS://[::1]:443/socket", true)]
    [Arguments("uri", """{"allowedSchemes":["id"],"allowNoHost":true}""", "id:bad%XZ", false)]
    [Arguments("http-url", """{"allowedSchemes":["HTTPS"],"noTrailingSlash":true}""", "http://example.test/x", false)]
    [Arguments("http-url", """{"noTrailingSlash":true}""", "https://example.test:443/?x=no", false)]
    [Arguments("http-url", """{"noTrailingSlash":true}""", "https://example.test:443#fragment/", true)]
    [Arguments("https-url", """{"allowedSchemes":["http","https"]}""", "http://example.test/x", false)]
    [Arguments("https-url", """{"noTrailingSlash":true}""", "https://example.test/a%2f", true)]
    public async Task UrlOptionsInspectRawPartsAndIntersectWithBaseFormat(string format, string options, string value, bool expected)
    {
        Definition compiled = Compile(Field($$$"""
            {"type":"string","format":"{{{format}}}","x-configurator":{"urlOptions":{{{options}}}}}
            """));
        Definition direct = DefinitionCodec.ParseJson(compiled.CanonicalBytes);
        foreach (Definition definition in new[] { compiled, direct })
        {
            DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation,
                Answers(new JsonObject { ["endpoint"] = value }.ToJsonString()));
            await Assert.That(result.IsReady).IsEqualTo(expected);
            await Assert.That(result.Diagnostics.Any(diagnostic => diagnostic.Code == "format-invalid")).IsEqualTo(!expected);
        }
    }

    [Test]
    [Arguments("en-US")]
    [Arguments("ar-SA")]
    [Arguments("tr-TR")]
    public async Task LexicalConstraintsDoNotFoldAffixesOrDependOnCulture(string cultureName)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            Definition definition = Compile(Field("""
                {"type":"string","format":"uri","x-configurator":{"startsWith":"ID:X.","endsWith":"-01","urlOptions":{"allowedSchemes":["ID"],"allowNoHost":true}}}
                """));
            foreach ((string value, bool expected) in new[] { ("ID:X.item-01", true), ("id:X.item-01", false), ("ID:X.item-02", false) })
                await Assert.That(DefinitionValidator.Validate(definition.Preparation,
                    Answers(new JsonObject { ["endpoint"] = value }.ToJsonString())).IsReady).IsEqualTo(expected);

            Definition unicode = Compile(Field("""
                {"type":"string","x-configurator":{"startsWith":"é","endsWith":"🙂"}}
                """));
            await Assert.That(DefinitionValidator.Validate(unicode.Preparation, Answers("""{"endpoint":"é-text🙂"}""")).IsReady).IsTrue();
            await Assert.That(DefinitionValidator.Validate(unicode.Preparation, Answers("""{"endpoint":"é-text🙂"}""")).IsReady).IsFalse();
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Test]
    [Arguments(64, 16, true)]
    [Arguments(65, 16, false)]
    [Arguments(64, 17, false)]
    public async Task AffixScalarCountAndClosedSchemeCountAreBounded(int affixCount, int schemeCount, bool admitted)
    {
        string affix = string.Concat(Enumerable.Repeat("🙂", affixCount));
        string affixField = new JsonObject
        {
            ["type"] = "string",
            ["x-configurator"] = new JsonObject { ["startsWith"] = affix, ["endsWith"] = affix }
        }.ToJsonString();
        string urlField = new JsonObject
        {
            ["type"] = "string",
            ["format"] = "uri",
            ["x-configurator"] = new JsonObject
            {
                ["urlOptions"] = new JsonObject
                {
                    ["allowedSchemes"] = new JsonArray(Enumerable.Range(start: 0, count: schemeCount)
                        .Select(i => (JsonNode?)JsonValue.Create("scheme" + i.ToString(CultureInfo.InvariantCulture))).ToArray())
                }
            }
        }.ToJsonString();
        await Assert.That(Failure(() => Compile(Field(affixField)))).IsEqualTo(affixCount == 65 ? "constraint-invalid" : null);
        await Assert.That(Failure(() => Compile(Field(urlField)))).IsEqualTo(schemeCount == 17 ? "constraint-invalid" : null);
        if (admitted)
            await Assert.That(DefinitionValidator.Validate(Compile(Field(affixField)).Preparation,
                Answers(new JsonObject { ["endpoint"] = affix }.ToJsonString())).IsReady).IsTrue();
    }

    [Test]
    [Arguments("""{"type":"string","x-configurator":{"StartsWith":"p"}}""", "member-unsupported")]
    [Arguments("""{"type":"string","x-configurator":{"ends-with":"p"}}""", "member-unsupported")]
    [Arguments("""{"type":"integer","x-configurator":{"startsWith":"p"}}""", "constraint-context")]
    [Arguments("""{"type":"string","x-configurator":{"endsWith":""}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","x-configurator":{"startsWith":3}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","x-configurator":{"urlOptions":{"noTrailingSlash":true}}}""", "constraint-context")]
    [Arguments("""{"type":"string","format":"hostname","x-configurator":{"urlOptions":{}}}""", "constraint-context")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"allowNoHost":true}}}""", "constraint-context")]
    [Arguments("""{"type":"string","format":"http-url","x-configurator":{"urlOptions":{"allowNoHost":true,"allowedSchemes":["http"]}}}""", "constraint-context")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"noTrailingSlash":"true"}}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"allow-no-host":true}}}""", "member-unsupported")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"allowedSchemes":[]}}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"allowedSchemes":["https","HTTPS"]}}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"allowedSchemes":["fıle"]}}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","format":"uri","x-configurator":{"urlOptions":{"allowedSchemes":["https:"]}}}""", "constraint-invalid")]
    [Arguments("""{"type":"string","format":"https-url","examples":["https://example.test/"],"x-configurator":{"sensitivity":"public","urlOptions":{"noTrailingSlash":true}}}""", "public-value-invalid")]
    [Arguments("""{"type":"string","examples":["svc-1"],"x-configurator":{"startsWith":"svc-"}}""", "public-value-protected")]
    public async Task MalformedLexicalMetadataAndInvalidPublicExamplesFailAdmission(string field, string code)
    {
        await Assert.That(Failure(() => Compile(Field(field)))).IsEqualTo(code);
        Definition baseline = Compile(Field("""{"type":"string"}"""));
        JsonObject runtime = JsonNode.Parse(baseline.CanonicalBytes.Span)!.AsObject();
        runtime["configuration"]!["properties"]!["endpoint"] = JsonNode.Parse(field);
        await Assert.That(Failure(() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(runtime.ToJsonString())))).IsEqualTo(code);
    }

    [Test]
    [Arguments("""{"type":"string","format":"hostname","x-configurator":{"sensitivity":"public","assertFormat":true}}""", "member-unsupported")]
    [Arguments("""{"type":"string","pattern":"^a+$","x-configurator":{"sensitivity":"public"}}""", "member-unsupported")]
    [Arguments("""{"type":"string","format":"date-time","x-configurator":{"sensitivity":"public"}}""", "format-unsupported")]
    [Arguments("""{"type":"integer","format":"hostname","x-configurator":{"sensitivity":"public"}}""", "constraint-context")]
    public async Task RetiredOrUnboundedFormatSemanticsRejectAtAuthoring(string field, string code)
    {
        await Assert.That(Failure(() => Compile(Field(field)))).IsEqualTo(code);
    }

    [Test]
    public async Task DefaultTextAndPlaceholderNeverMaterializeIntoAnswersOrArtifacts()
    {
        Definition definition = Compile(Field("""
            {"type":"integer","minimum":1,"x-configurator":{"sensitivity":"public","placeholder":"30",
              "defaultText":"Target uses 30 seconds when omitted","units":"seconds"}}
            """));
        FieldDefinition field = definition.Preparation.Fields.Single();
        DefinitionValidationResult result = DefinitionValidator.Validate(definition.Preparation, Answers("{}"));

        await Assert.That(field.PresentationMetadata.Placeholder).IsEqualTo("30");
        await Assert.That(field.PresentationMetadata.DefaultText).IsEqualTo("Target uses 30 seconds when omitted");
        await Assert.That(field.Default).IsNull();
        await Assert.That(field.InitialValue).IsNull();
        DefinitionArtifactResult artifact = DefinitionArtifactComposer.Compose(definition.Preparation, definition.Preparation.Artifacts.Single().Id, Answers("{}"));
        await Assert.That(result.IsReady).IsTrue();
        await Assert.That(artifact.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(artifact.Artifact!.Bytes.Span)).IsEqualTo("{}");
        await Assert.That(result.TryGetEffectiveValue(DefinitionPath.Parse("/endpoint"), out _)).IsFalse();
    }

    [Test]
    [Arguments("""{"type":"string","examples":["sample-token"],"x-configurator":{"sensitivity":"secret"}}""", "public-value-protected")]
    [Arguments("""{"type":"string","default":"sample-token","x-configurator":{"sensitivity":"secret"}}""", "public-value-protected")]
    [Arguments("""{"type":"string","x-configurator":{"sensitivity":"secret","initialValue":"sample-token"}}""", "public-value-invalid")]
    [Arguments("""{"type":"string","x-configurator":{"sensitivity":"secret","placeholder":"sk-live-0000"}}""", "public-value-protected")]
    [Arguments("""{"type":"string","x-configurator":{"sensitivity":"sensitive","placeholder":"db-password"}}""", "public-value-protected")]
    [Arguments("""{"type":"string","x-configurator":{"sensitivity":"public","placeholder":"<script>"}}""", "text-invalid")]
    [Arguments("""{"type":"string","x-configurator":{"sensitivity":"public","defaultText":"Uses \u0007 bell"}}""", "text-invalid")]
    [Arguments("""{"type":"string","deprecated":true,"x-configurator":{"sensitivity":"public","deprecationMessage":"Use <b>new</b>"}}""", "text-invalid")]
    [Arguments("""{"type":"string","x-configurator":{"sensitivity":"public","deprecationMessage":"Not deprecated"}}""", "deprecation-invalid")]
    public async Task SensitivityFloorRejectsExemplarsAndMarkupWithValueFreeCodes(string field, string code)
    {
        DefinitionException? failure = null;
        try { _ = Compile(Field(field)); }
        catch (DefinitionException exception) { failure = exception; }
        await Assert.That(failure?.Code).IsEqualTo(code);
        await Assert.That(failure!.ToString()).DoesNotContain("sk-live-0000");
        await Assert.That(failure.ToString()).DoesNotContain("sample-token");
    }

    private static string Field(string schema) => """
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"
        """ + FamilyId + """
        ","revision":1},
         "project":{"id":"formats.sample","name":"Formats Sample"},"applicationVersions":["1.0"],
         "outputs":{"settings.json":{"format":"json"}},
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
           "properties":{"endpoint":
        """ + schema + "}}}";

    private static Definition Compile(string source) =>
        DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseJson(Encoding.UTF8.GetBytes(source)));

    private static AnswerSnapshot Answers(string values) => AnswerSnapshotCodec.ParseJson(Encoding.UTF8.GetBytes(
        JsonNode.Parse("""{"answerContractVersion":"0.0.1","omitted":[]}""")!.AsObject()
            .Also(root => root["values"] = JsonNode.Parse(values)).ToJsonString()));

    private static string? Failure(Func<Definition> action)
    {
        try { _ = action(); }
        catch (DefinitionException exception) { return exception.Code; }
        return null;
    }
}

internal static class JsonObjectExtensions
{
    internal static JsonObject Also(this JsonObject node, Action<JsonObject> change)
    {
        change(node);
        return node;
    }
}
