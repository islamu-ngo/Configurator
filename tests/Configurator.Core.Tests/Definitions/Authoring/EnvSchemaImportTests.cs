namespace Configurator.Core.Tests.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

public sealed class EnvSchemaImportTests
{
    private static readonly bool[] InferredRequiredness = [true, true, false, false, true];

    [Test]
    [Arguments(EnvSchemaMetadata.Direct)]
    [Arguments(EnvSchemaMetadata.Reviewed)]
    public async Task PrefixPublicDefaultNeverLowersProtection(EnvSchemaMetadata metadata)
    {
        const string input = """
            # @defaultSensitive=inferFromPrefix(PUBLIC_)
            # ---
            PUBLIC_LABEL=visible-label
            # SYNTH_NONMATCH_PROSE
            PRIVATE_LABEL=SYNTH_NONMATCH_VALUE
            # @sensitive
            PUBLIC_TOKEN=SYNTH_SENSITIVE_VALUE
            # @internal
            PUBLIC_CONTROL=SYNTH_INTERNAL_VALUE
            # @public
            PUBLIC_LOOKUP=keychain('SYNTH_LOCATOR_VALUE')
            # @public
            OVERRIDE=reviewed-text
            """;
        var result = Read(input, new(EnvironmentDestinationDialect.Compose,
            EnvSchemaUnsupportedPolicy.ManualSecret, metadata));
        await Assert.That(result.Diagnostics.Count).IsEqualTo(0);
        var candidate = result.Candidate!;
        var fields = candidate.Fields.ToDictionary(x => x.Key, StringComparer.Ordinal);
        bool reviewed = metadata == EnvSchemaMetadata.Reviewed;
        // A single independent oracle reports both polarity failures and
        // disclosure without printing the protected contents themselves.
        await Assert.That(new[]
        {
            !fields["PUBLIC_LABEL"].Sensitive,
            fields["PRIVATE_LABEL"].Sensitive,
            fields["PUBLIC_TOKEN"].Sensitive,
            fields["PUBLIC_LOOKUP"].Sensitive,
            !fields["OVERRIDE"].Sensitive,
            !fields.ContainsKey("PUBLIC_CONTROL"),
            fields["PUBLIC_LABEL"].PublicDefault == (reviewed ? "visible-label" : null),
            !candidate.Configuration.GetRawText().Contains("SYNTH_", StringComparison.Ordinal),
            !Encoding.UTF8.GetString(Admit(candidate).CanonicalBytes.Span).Contains("SYNTH_", StringComparison.Ordinal)
        }).IsEquivalentTo(Enumerable.Repeat(true, 9));
    }

    private static readonly EnvSchemaScaffoldIdentity Identity = new(
        Guid.Parse("1a960e36-89cf-493b-a3a6-6b1f26dce976"), 1,
        "night.lantern", "Night Lantern", "1.0.0");

    [Test]
    [Arguments(EnvironmentDestinationDialect.DockerRun, "FLAGS=[true,false]\nLABELS=elm|ash\nMAP={\"lamp\":true}\n")]
    [Arguments(EnvironmentDestinationDialect.Compose, "FLAGS=\"[true,false]\"\nLABELS=\"elm|ash\"\nMAP=\"{\\\"lamp\\\":true}\"\n")]
    public async Task CompoundCopiesComposeWithoutLosingTheirTypes(EnvironmentDestinationDialect dialect, string expected)
    {
        const string input = """
            # @defaultSensitive=false
            # ---
            # @type=array(items=boolean,encoding=json,minItems=1,maxItems=2)
            FLAGS=
            # @type=array(items=string,encoding=delimiter,separator='|',minItems=1,maxItems=2)
            LABELS=
            # @type=record(values=boolean,encoding=json,minProperties=1,maxProperties=2)
            MAP=
            """;
        var result = Read(input, new(dialect));
        await Assert.That(string.Join(",", result.Diagnostics.Select(x => x.Code))).IsEqualTo("");
        Definition admitted = Admit(result.Candidate!);
        using var pass = DefinitionBundleComposer.ComposeActive(admitted.Preparation,
            Answers("""{"FLAGS":[true,false],"LABELS":["elm","ash"],"MAP":{"lamp":true}}"""));
        await Assert.That(string.Join(",", pass.Diagnostics.Select(x => x.Code))).IsEqualTo("");
        await Assert.That(pass.Artifacts.Single().Bytes.Span.SequenceEqual(Encoding.UTF8.GetBytes(expected))).IsTrue();
        using var collision = DefinitionBundleComposer.ComposeActive(admitted.Preparation,
            Answers("""{"FLAGS":[true,false],"LABELS":["elm|ash"],"MAP":{"lamp":true}}"""));
        await Assert.That(collision.Succeeded).IsFalse();
        var inverse = DefinitionImport.CaptureEditableScope(admitted.Preparation, admitted.Preparation.Artifacts.Single().Id, Answers("{}"));
        await Assert.That(inverse.TryConvertValue("LABELS", "elm|ash", out var labels)).IsTrue();
        await Assert.That(labels[1].GetString()).IsEqualTo("ash");
        await Assert.That(inverse.TryConvertValue("MAP", """{"a":true,"\u0061":false}""", out _)).IsFalse();
    }

    [Test]
    public async Task DeclaredSelectorAndCompoundPredicateControlDerivedOutput()
    {
        const string source = """
            # @defaultRequired=false @defaultSensitive=false @currentEnv=$APP_ENV
            # ---
            APP_ENV=
            # @type=boolean
            TRAINING=
            LABEL=
            # @when(and(forEnv('trial'),or(eq($TRAINING,true),not(isEmpty($LABEL)))))
            RESULT=concat(upper($APP_ENV),'-',0,false)
            """;
        var result = Read(source, new(EnvironmentDestinationDialect.DockerRun, Bind: ["RESULT"]));
        await Assert.That(string.Join(",", result.Diagnostics.Select(x => x.Code))).IsEqualTo("");
        var admitted = Admit(result.Candidate!);
        await Assert.That(!result.Candidate!.Configuration.GetProperty("properties").TryGetProperty("RESULT", out _)).IsTrue();
        using var active = DefinitionBundleComposer.ComposeActive(admitted.Preparation,
            Answers("""{"APP_ENV":"trial","TRAINING":true,"LABEL":""}"""));
        await Assert.That(active.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(active.Artifacts.Single().Bytes.Span)).IsEqualTo("RESULT=TRIAL-0false\n");
        using var inactive = DefinitionBundleComposer.ComposeActive(admitted.Preparation,
            Answers("""{"APP_ENV":"trial","TRAINING":false,"LABEL":""}"""));
        await Assert.That(inactive.Artifacts.All(x => x.ByteLength == 0)).IsTrue();
    }

    [Test]
    [Arguments(EnvSchemaMetadata.Direct)]
    [Arguments(EnvSchemaMetadata.Reviewed)]
    public async Task GuardProtectionPropagatesThroughPublicPrefixAndDerivation(EnvSchemaMetadata mode)
    {
        const string source = """
            # @defaultRequired=false @defaultSensitive=inferFromPrefix(PUBLIC_)
            # ---
            # @type=boolean
            GUARD=
            # @public @when(eq($GUARD,true))
            PUBLIC_LABEL=SYNTH_FLOOR_CANARY
            # @public
            PUBLIC_RESULT=upper($PUBLIC_LABEL)
            """;
        var result = Read(source, new(EnvironmentDestinationDialect.DockerRun, Metadata: mode, Bind: ["PUBLIC_RESULT"]));
        await Assert.That(string.Join(",", result.Diagnostics.Select(x => x.Code))).IsEqualTo("");
        var candidate = result.Candidate!;
        await Assert.That(candidate.Fields.All(x => x.Sensitive)).IsTrue();
        await Assert.That(candidate.Configuration.GetRawText().Contains("SYNTH_FLOOR_CANARY", StringComparison.Ordinal)).IsFalse();
        Definition admitted = Admit(candidate);
        using var allowed = DefinitionBundleComposer.ComposeActive(admitted.Preparation, Answers("""{"GUARD":true,"PUBLIC_LABEL":"night"}"""));
        await Assert.That(allowed.Succeeded).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(allowed.Artifacts.Single().Bytes.Span)).IsEqualTo("PUBLIC_RESULT=NIGHT\n");
        using var unavailable = DefinitionBundleComposer.ComposeActive(admitted.Preparation, Answers("""{"PUBLIC_LABEL":"night"}"""));
        await Assert.That(unavailable.Artifacts.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments("array(items=string,encoding=delimiter,separator='12345678901234567')", "env-schema-constraint")]
    [Arguments("record(values=string,encoding=delimiter,separator='|')", "env-schema-constraint")]
    [Arguments("array(items=string,maxItems=2)", "env-schema-constraint")]
    public async Task ExcludedCompoundStillRequiresAnEquivalentCodec(string type, string code)
    {
        var result = Read($"KEEP=\n# @type={type}\nHIDDEN=\n",
            new(EnvironmentDestinationDialect.Compose, Pick: ["KEEP"]));
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(result.Diagnostics.Any(x => x.Code == code)).IsTrue();
    }

    [Test]
    [Arguments("# @currentEnv=APP_ENV\n# ---\nAPP_ENV=\n", "env-schema-root-option")]
    [Arguments("# @currentEnv=$APP_ENV\n# ---\nOTHER=\n", "env-schema-selector")]
    [Arguments("KEEP=\n# @type=number\nNUM=\nHIDDEN=upper($NUM)\n", "env-schema-expression")]
    [Arguments("KEEP=\n# @internal\nCONTROL=\nHIDDEN=upper($CONTROL)\n", "env-schema-reference")]
    public async Task UnrepresentableDependenciesRefuseBeforeSelection(string source, string code)
    {
        var result = Read(source, new(EnvironmentDestinationDialect.Compose,
            Pick: source.StartsWith("KEEP", StringComparison.Ordinal) ? ["KEEP"] : default));
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(result.Diagnostics.Any(x => x.Code == code)).IsTrue();
    }

    [Test]
    [Arguments(EnvironmentDestinationDialect.DockerRun, "A_EMPTY=\nZ_NOTE=$MOON\n")]
    [Arguments(EnvironmentDestinationDialect.Compose, "A_EMPTY=\"\"\nZ_NOTE=\"$$MOON\"\n")]
    public async Task AdmittedFileProducesLiteralBytes(EnvironmentDestinationDialect dialect, string expected)
    {
        EnvSchemaImportResult result = Read(
            "# @defaultRequired=false\r\n# ---\r\n# @public\r\nZ_NOTE=\r\n# @public\r\nA_EMPTY=\"\"\r\nABSENT=\r\n",
            new(dialect, Metadata: EnvSchemaMetadata.Reviewed));
        await Assert.That(result.Diagnostics.Count).IsEqualTo(0);
        EnvSchemaCandidate candidate = result.Candidate!;
        await Assert.That(candidate.Fields[0].Position).IsEqualTo(new EnvSchemaPosition(4, 1, 1, 7));
        await Assert.That(candidate.Fields[1].Literal).IsEqualTo(EnvSchemaLiteralState.Empty);
        Definition admitted = Admit(candidate);
        using DefinitionBundleResult bundle = DefinitionBundleComposer.ComposeActive(admitted.Preparation,
            Answers("""{"A_EMPTY":"","Z_NOTE":"$MOON"}"""));
        await Assert.That(bundle.Succeeded).IsTrue();
        await Assert.That(bundle.Artifacts.Single().Bytes.Span.SequenceEqual(Encoding.UTF8.GetBytes(expected))).IsTrue();
    }

    [Test]
    [Arguments("op")]
    [Arguments("awsSecret")]
    [Arguments("varlock")]
    [Arguments("keychain")]
    public async Task LookupNeedsManualPolicyAndNoPrivateTextReachesAdmittedFile(string lookup)
    {
        string source = "# PRIVATE_COMMENT_Q7\n# @public @example('PRIVATE_EXAMPLE_Q7')\n" +
            $"TOKEN={lookup}('PRIVATE_LOCATOR_Q7') # PRIVATE_TRAILING_Q7\n";
        var options = new EnvSchemaImportOptions(EnvironmentDestinationDialect.Compose, Metadata: EnvSchemaMetadata.Reviewed);
        EnvSchemaImportResult failed = Read(source, options);
        await Assert.That(failed.Candidate).IsNull();
        await Assert.That(failed.Diagnostics.Single().Code).IsEqualTo("env-schema-resolver");
        EnvSchemaImportResult manual = Read(source, options with { Unsupported = EnvSchemaUnsupportedPolicy.ManualSecret });
        await Assert.That(manual.Diagnostics.Count).IsEqualTo(0);
        EnvSchemaCandidate candidate = manual.Candidate!;
        await Assert.That(candidate.Fields.Single().RequiresManualInput).IsTrue();
        await Assert.That(candidate.Fields.Single().Sensitive).IsTrue();
        Definition admitted = Admit(candidate);
        var surfaces = new[]
        {
            Encoding.UTF8.GetString(admitted.CanonicalBytes.Span),
            candidate.Configuration.GetRawText(), JsonSerializer.Serialize(manual.Transformations),
            JsonSerializer.Serialize(failed.Diagnostics), JsonSerializer.Serialize(failed.Transformations)
        };
        await Assert.That(surfaces.Any(s => s.Contains("PRIVATE_", StringComparison.Ordinal))).IsFalse();
        using DefinitionBundleResult empty = DefinitionBundleComposer.ComposeActive(admitted.Preparation, Answers("{}"));
        await Assert.That(empty.Succeeded).IsFalse();
        using DefinitionBundleResult supplied = DefinitionBundleComposer.ComposeActive(admitted.Preparation, Answers("""{"TOKEN":"entered"}"""));
        await Assert.That(supplied.Succeeded).IsTrue();
    }

    [Test]
    [Arguments("pick", "@plugin('MARKER_Q7')", "env-schema-execution")]
    [Arguments("omit", "@import('MARKER_Q7')", "env-schema-import")]
    [Arguments("internal", "@regex('MARKER_Q7')", "env-schema-constraint")]
    [Arguments("unbound", "@quartzUnknown('MARKER_Q7')", "env-schema-directive")]
    [Arguments("pick", "@required @optional", "env-schema-conflict")]
    public async Task FilteringCannotHideDirective(string filter, string directive, string code)
    {
        var options = new EnvSchemaImportOptions(EnvironmentDestinationDialect.DockerRun,
            EnvSchemaUnsupportedPolicy.ManualSecret, EnvSchemaMetadata.Reviewed,
            Pick: filter == "pick" ? ["KEEP"] : default,
            Omit: filter == "omit" ? ["HIDDEN"] : default,
            Bind: filter == "unbound" ? ["KEEP"] : default);
        string internalFlag = filter == "internal" ? "# @internal\n" : "";
        var control = Read("KEEP=\n" + internalFlag + "# Ordinary prose @plugin.\nHIDDEN=\n", options);
        await Assert.That(Admit(control.Candidate!).Preparation.Artifacts.Count).IsEqualTo(1);
        var result = Read("KEEP=\n" + internalFlag + $"# # {directive}\nHIDDEN=\n", options);
        await Assert.That(result.Candidate).IsNull();
        var failure = result.Diagnostics.Single();
        await Assert.That(failure.Code).IsEqualTo(code);
        await Assert.That(failure.Path.ItemOrdinal).IsEqualTo(2);
        await Assert.That(failure.Path.Line).IsEqualTo(filter == "internal" ? 3 : 2);
        await Assert.That(failure.Path.Column > 4).IsTrue();
        await Assert.That(JsonSerializer.Serialize(result.Transformations).Contains("MARKER_Q7", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task DefaultsAreFileLocalAndMetadataRequiresReview()
    {
        const string source = """
            # @defaultRequired=infer @defaultSensitive=inferFromPrefix(PUBLIC_)
            # ---
            # Lantern guidance.
            # @public @docs('Handbook','https://unit.invalid/guide') @docs('Reject','https://unit.invalid/?fake=CANARY_Q7') @deprecated('Old hint')
            ZERO=0
            FALSE=false
            EMPTY=""
            ABSENT=
            PRIV_LABEL=secret-text
            """;
        var options = new EnvSchemaImportOptions(EnvironmentDestinationDialect.Compose, Metadata: EnvSchemaMetadata.Reviewed);
        var reviewed = Read(source, options);
        await Assert.That(reviewed.Diagnostics.Count).IsEqualTo(0);
        var facts = reviewed.Candidate!.Fields;
        await Assert.That(facts.Select(f => f.Required).SequenceEqual(InferredRequiredness)).IsTrue();
        await Assert.That(facts[^1].Sensitive).IsTrue();
        Definition definition = Admit(reviewed.Candidate);
        string authored = Encoding.UTF8.GetString(definition.CanonicalBytes.Span);
        await Assert.That(authored.Contains("Lantern guidance.", StringComparison.Ordinal)).IsTrue();
        await Assert.That(authored.Contains("CANARY_Q7", StringComparison.Ordinal)).IsFalse();
        var direct = Read(source, options with { Metadata = EnvSchemaMetadata.Direct });
        await Assert.That(direct.Candidate!.Configuration.GetRawText().Contains("Lantern guidance.", StringComparison.Ordinal)).IsFalse();
        var other = Read("FRESH=\n", options).Candidate!.Fields.Single();
        await Assert.That(other.Required && other.Sensitive && other.Position.Line == 1).IsTrue();
    }

    [Test]
    [Arguments("string(minLength=2,maxLength=4,startsWith='a',endsWith='z')", "\"az\"", "\"abcy\"")]
    [Arguments("string(isLength=3)", "\"abc\"", "\"ab\"")]
    [Arguments("number(min=2,max=6,isInt=true,isDivisibleBy=2)", "6", "5")]
    [Arguments("number(min=0,max=4,isInt=false,isDivisibleBy=0.5)", "0.5", "0.7")]
    [Arguments("boolean", "false", "\"false\"")]
    [Arguments("enum('dawn','dusk')", "\"dusk\"", "\"DUSK\"")]
    [Arguments("port", "65535", "65536")]
    [Arguments("url(allowedProtocols=['https'],noTrailingSlash=true,allowNoHost=false)", "\"https://unit.invalid/p\"", "\"https://unit.invalid/p/\"")]
    [Arguments("isoDate", "\"2024-02-29\"", "\"2026-02-29\"")]
    [Arguments("duration", "\"PT15M\"", "\"15 minutes\"")]
    [Arguments("isoDateTime", "\"2026-03-01T10:30:59Z\"", "\"2026-03-01T10:30:60Z\"")]
    [Arguments("timeZone", "\"Etc/UTC\"", "\"+01:00\"")]
    [Arguments("domain", "\"unit.invalid\"", "\"https://unit.invalid/p\"")]
    [Arguments("email", "\"lane@unit.invalid\"", "\"lane@@unit.invalid\"")]
    [Arguments("ipv4", "\"192.0.2.1\"", "\"192.0.2.256\"")]
    [Arguments("ipv6", "\"2001:db8::1\"", "\"192.0.2.1\"")]
    [Arguments("ip", "\"2001:db8::1\"", "\"2001:::1\"")]
    [Arguments("semver", "\"1.2.3\"", "\"1.2\"")]
    [Arguments("uuid", "\"5e219e75-367f-40f0-af3f-0847f1860ab1\"", "\"not-a-uuid\"")]
    public async Task ConstraintsSurviveCoreAdmission(string type, string accepted, string rejected)
    {
        var result = Read($"# @public @type={type}\nINPUT=\n", new(EnvironmentDestinationDialect.DockerRun,
            Metadata: EnvSchemaMetadata.Reviewed));
        await Assert.That(string.Join(",", result.Diagnostics.Select(d => d.Code))).IsEqualTo("");
        Definition definition = Admit(result.Candidate!);
        using var pass = DefinitionBundleComposer.ComposeActive(definition.Preparation, Answers("{\"INPUT\":" + accepted + "}"));
        using var fail = DefinitionBundleComposer.ComposeActive(definition.Preparation, Answers("{\"INPUT\":" + rejected + "}"));
        await Assert.That(pass.Succeeded).IsTrue();
        await Assert.That(fail.Succeeded).IsFalse();
    }

    [Test]
    [Arguments(100, 100, "env-schema-directive")]
    [Arguments(101, 1, "env-schema-limit")]
    public async Task DiagnosticCapNeverReturnsPartialLedger(int count, int visible, string code)
    {
        string source = string.Concat(Enumerable.Range(1, count).Select(i => $"# @quartzUnknown\nTEST_{i}=\n"));
        var result = Read(source, new(EnvironmentDestinationDialect.Compose));
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(result.Diagnostics.Count).IsEqualTo(visible);
        await Assert.That(result.Diagnostics.All(d => d.Code == code)).IsTrue();
        if (count > 100) await Assert.That(result.Transformations).IsEmpty();
    }

    [Test]
    public async Task InvalidUtf8AfterSelectedFieldRefusesWithoutDecodeReplacement()
    {
        byte[] source = [.. Encoding.UTF8.GetBytes("KEEP=\n# "), 0xc0, 0x80];
        var result = EnvSchemaReader.Import(source, new(EnvironmentDestinationDialect.Compose, Pick: ["KEEP"]));
        await Assert.That(result.Candidate).IsNull();
        await Assert.That(result.Diagnostics.Single()).IsEqualTo(new EnvSchemaDiagnostic("env-schema-utf8", new(2, 3)));
    }

    [Test]
    [Arguments(4096, false)]
    [Arguments(4097, true)]
    public async Task LedgerCapRetainsAllRowsOrNone(int rows, bool exceeds)
    {
        string source = "KEEP=\n" + string.Concat(Enumerable.Range(1, 2047).Select(i => $"# @internal\nD_{i}=\n"));
        // 2047 internal items contribute field + discard rows. The last visible
        // field contributes one more row at either boundary.
        source = rows == 4096
            ? "ADDITIONAL=\n" + source
            : "ADDITIONAL=\nEXTRA=\n" + source;
        var result = Read(source, new(EnvironmentDestinationDialect.Compose));
        if (exceeds)
        {
            await Assert.That(result.Candidate).IsNull();
            await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("env-schema-limit");
            await Assert.That(result.Transformations).IsEmpty();
        }
        else
        {
            await Assert.That(result.Candidate is not null).IsTrue();
            await Assert.That(result.Transformations.Count).IsEqualTo(4096);
        }
    }

    [Test]
    [Arguments("bytes", Configurator.Core.Composition.CompositionLimits.DefaultAggregateSourceBytes)]
    [Arguments("events", Configurator.Core.Composition.CompositionLimits.DefaultParserEvents)]
    [Arguments("scalar", Configurator.Core.Composition.CompositionLimits.DefaultScalarCharacters)]
    [Arguments("depth", Configurator.Core.Composition.CompositionLimits.DefaultNestingDepth)]
    public async Task StructuralBoundRefusesOnlyAfterCrossingProductionLimit(string counter, int limit)
    {
        var at = Import(limit);
        var over = Import(limit + 1);
        await Assert.That(string.Join(",", at.Diagnostics.Select(d => d.Code))).IsEqualTo("");
        await Assert.That(at.Candidate is not null).IsTrue();
        await Assert.That(over.Diagnostics.Single().Code).IsEqualTo("env-schema-limit");
        await Assert.That(over.Candidate is null && over.Transformations.Count == 0).IsTrue();

        EnvSchemaImportResult Import(int n) => Read(counter switch
        {
            "bytes" => "OK=\n" + new string(' ', n - 4),
            "events" => "OK=\n" + string.Concat(Enumerable.Repeat("#\n", n - 1)),
            "scalar" => "OK=" + new string('x', n),
            _ => "# @icon(" + new string('[', n - 2) + "0" + new string(']', n - 2) + ")\nOK=\n"
        }, new(EnvironmentDestinationDialect.Compose));
    }

    [Test]
    [Arguments("randomHex(32)", true)]
    [Arguments("randomHex(30)", false)]
    [Arguments("randomString(22)", true)]
    [Arguments("randomString(21)", false)]
    [Arguments("uuidv4()", false)]
    [Arguments("md5('lantern')", false)]
    public async Task GeneratorFloorDoesNotProduceAdmittedAnswer(string recipe, bool supported)
    {
        var result = Read($"# @public\nTOKEN={recipe}\n", new(EnvironmentDestinationDialect.Compose,
            EnvSchemaUnsupportedPolicy.ManualSecret));
        if (!supported)
        {
            await Assert.That(result.Candidate).IsNull();
            await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("env-schema-generator");
            return;
        }
        Definition admitted = Admit(result.Candidate!);
        await Assert.That(result.Candidate!.Fields.Single().Sensitive).IsTrue();
        using var preparation = DefinitionBundleComposer.ComposeActive(admitted.Preparation, Answers("{}"));
        await Assert.That(preparation.Succeeded).IsFalse();
    }

    [Test]
    public async Task SourceFileAndItemOrdinalsDoNotAlias()
    {
        var result = Read("KEEP=\n# @import('x')\nHIDDEN=\n",
            new(EnvironmentDestinationDialect.Compose, Pick: ["KEEP"], DocumentOrdinal: 5));
        EnvSchemaPosition at = result.Diagnostics.Single().Path;
        await Assert.That(at.ItemOrdinal).IsEqualTo(2);
        await Assert.That(at.DocumentOrdinal).IsEqualTo(5);
        await Assert.That(at.Line).IsEqualTo(2);
        await Assert.That(at.Column).IsEqualTo(3);
        await Assert.That(result.LocatedTransformations.Single(x => x.Entry.Classification == "unsupported").Position)
            .IsEqualTo(at);
        await Assert.That(result.Transformations.All(x => x.DocumentOrdinal == 5)).IsTrue();
    }

    [Test]
    [Arguments("pick")]
    [Arguments("omit")]
    [Arguments("internal")]
    [Arguments("unbound")]
    public async Task CompleteRefusalMatrixRunsInEverySelectionRoute(string route)
    {
        var options = new EnvSchemaImportOptions(EnvironmentDestinationDialect.Compose,
            EnvSchemaUnsupportedPolicy.ManualSecret,
            Pick: route == "pick" ? ["KEEP"] : default,
            Omit: route == "omit" ? ["TARGET"] : default,
            Bind: route == "unbound" ? ["KEEP"] : default);
        string prefix = "KEEP=\n" + (route == "internal" ? "# @internal\n" : "");
        var control = Read(prefix + "# Contact prose @plugin.\nTARGET=\n", options);
        await Assert.That(Admit(control.Candidate!).Preparation.Artifacts.Single().EnvironmentDialect)
            .IsEqualTo(EnvironmentDestinationDialect.Compose);
        foreach (var (bad, expected) in new (string, string)[]
        {
            ("# # @quartzUnknown\nTARGET=\n", "env-schema-directive"),
            ("# # @type(\nTARGET=\n", "env-schema-syntax"),
            ("# # @optional @optional\nTARGET=\n", "env-schema-conflict"),
            ("# # @optional @required\nTARGET=\n", "env-schema-conflict"),
            ("# # @import('./shape.env.schema')\nTARGET=\n", "env-schema-import"),
            ("# # @import('https://unit.invalid/schema#pinned')\nTARGET=\n", "env-schema-import"),
            ("# # @import('~/shape.env.schema')\nTARGET=\n", "env-schema-import"),
            ("# # @import('npm:shape')\nTARGET=\n", "env-schema-import"),
            ("# # @plugin('denied')\nTARGET=\n", "env-schema-execution"),
            ("# @optional # # @plugin('denied')\nTARGET=\n", "env-schema-execution"),
            ("# # @regex('text')\nTARGET=\n", "env-schema-constraint"),
            ("# # @cascade\nTARGET=\n", "env-schema-runtime-effect"),
            ("# # @inject\nTARGET=\n", "env-schema-runtime-effect"),
            ("# # @disable\nTARGET=\n", "env-schema-runtime-effect"),
            ("# # @type=number(coerce=true)\nTARGET=\n", "env-schema-constraint"),
            ("TARGET=$(do-not-call)\n", "env-schema-expression"),
            ("TARGET=op()\n", "env-schema-expression"),
            ("TARGET=op('one','two')\n", "env-schema-expression"),
            ("TARGET=unknownLookup('single')\n", "env-schema-expression")
        })
        {
            foreach (var dialect in Enum.GetValues<EnvironmentDestinationDialect>())
                foreach (var policy in Enum.GetValues<EnvSchemaUnsupportedPolicy>())
                {
                    var result = Read(prefix + bad, options with { Dialect = dialect, Unsupported = policy });
                    await Assert.That(result.Candidate).IsNull();
                    await Assert.That(result.Diagnostics.Any(d => d.Code == expected)).IsTrue();
                }
        }
    }

    [Test]
    [Arguments(EnvironmentDestinationDialect.DockerRun, "docker-run")]
    [Arguments(EnvironmentDestinationDialect.Compose, "compose")]
    public async Task IndependentJsonWireRowsAreExecuted(EnvironmentDestinationDialect dialect, string wireName)
    {
        using Stream stream = typeof(EnvSchemaImportTests).Assembly.GetManifestResourceStream("EnvSchema.Vectors")!;
        using var catalog = JsonDocument.Parse(stream);
        foreach (var row in catalog.RootElement.GetProperty("wire").EnumerateArray())
        {
            byte[] bytes = Encoding.UTF8.GetBytes(row.GetProperty("source").GetString()!);
            if (row.TryGetProperty("appendHex", out var suffix))
                bytes = [.. bytes, .. Convert.FromHexString(suffix.GetString()!)];
            var result = EnvSchemaReader.Import(bytes, new(dialect, Metadata:
                row.TryGetProperty("metadata", out var mode) && mode.GetString() == "direct"
                    ? EnvSchemaMetadata.Direct : EnvSchemaMetadata.Reviewed,
                Pick: Keys(row, "pick"), Omit: Keys(row, "omit"), Bind: Keys(row, "bind")));
            var expect = row.GetProperty("expect");
            if (expect.TryGetProperty("diagnostic", out var diagnostic))
            {
                var failure = result.Diagnostics.Single();
                await Assert.That(result.Candidate).IsNull();
                await Assert.That(failure.Code).IsEqualTo(diagnostic.GetProperty("kind").GetString() switch
                {
                    "source-cannot-grant-file-access" => "env-schema-import",
                    "invalid-utf8" => "env-schema-utf8",
                    "duplicate-key" => "env-schema-duplicate",
                    "invalid-key" => "env-schema-key",
                    "unknown-directive" => "env-schema-directive",
                    _ => throw new InvalidOperationException("Unmapped expected diagnostic kind.")
                });
                await Assert.That(failure.Path.Line).IsEqualTo(diagnostic.GetProperty("line").GetInt32());
                await Assert.That(failure.Path.Column).IsEqualTo(diagnostic.GetProperty("column").GetInt32());
                if (diagnostic.TryGetProperty("ordinal", out var ordinal))
                    await Assert.That(failure.Path.ItemOrdinal).IsEqualTo(ordinal.GetInt32());
            }
            else
            {
                await Assert.That(result.Diagnostics.Count).IsEqualTo(0);
                var candidate = result.Candidate!;
                var fields = expect.GetProperty("fields");
                await Assert.That(candidate.Fields.Count).IsEqualTo(fields.GetArrayLength());
                for (int i = 0; i < fields.GetArrayLength(); i++)
                {
                    var xml = fields[i];
                    var field = candidate.Fields[i];
                    await Assert.That(field.Key).IsEqualTo(xml.GetProperty("key").GetString());
                    await Assert.That(field.Position.ItemOrdinal).IsEqualTo(xml.GetProperty("ordinal").GetInt32());
                    await Assert.That(field.Position.Line).IsEqualTo(xml.GetProperty("line").GetInt32());
                    await Assert.That(field.Position.Column).IsEqualTo(xml.GetProperty("column").GetInt32());
                    await Assert.That(field.Type).IsEqualTo(xml.GetProperty("type").GetString());
                    await Assert.That(field.Required).IsEqualTo(xml.GetProperty("required").GetBoolean());
                    await Assert.That(field.Sensitive).IsEqualTo(xml.GetProperty("sensitive").GetBoolean());
                    if (xml.TryGetProperty("literal", out var literal))
                        await Assert.That(field.Literal).IsEqualTo(Enum.Parse<EnvSchemaLiteralState>(literal.GetString()!, true));
                    if (xml.TryGetProperty("publicDefault", out var value))
                        await Assert.That(field.PublicDefault).IsEqualTo(value.GetString());
                }
                Definition admitted = Admit(candidate);
                if (row.TryGetProperty("output", out var output))
                {
                    using var bundle = DefinitionBundleComposer.ComposeActive(admitted.Preparation,
                        Answers(row.GetProperty("answers").GetRawText()));
                    await Assert.That(bundle.Succeeded).IsTrue();
                    await Assert.That(bundle.Artifacts.Single().Bytes.Span.SequenceEqual(
                        Encoding.UTF8.GetBytes(output.GetProperty(wireName).GetString()!))).IsTrue();
                }
            }
            if (row.TryGetProperty("canaries", out var canaries))
            {
                string publicConfiguration = result.Candidate?.Configuration.GetRawText() ?? "";
                foreach (var canary in canaries.EnumerateArray())
                    await Assert.That((publicConfiguration + JsonSerializer.Serialize(result.Diagnostics) +
                        JsonSerializer.Serialize(result.Transformations)).Contains(canary.GetString()!,
                            StringComparison.Ordinal)).IsFalse();
            }
        }

        static ImmutableArray<string> Keys(JsonElement row, string property) =>
            row.TryGetProperty(property, out var keys) ? [.. keys.EnumerateArray().Select(key => key.GetString()!)] : default;
    }

    private static EnvSchemaImportResult Read(string source, EnvSchemaImportOptions options)
        => EnvSchemaReader.Import(Encoding.UTF8.GetBytes(source), options);

    private static Definition Admit(EnvSchemaCandidate candidate) => DefinitionCodec.ParseJson(
        DefinitionAuthoringCompiler.Compile(candidate.CreateScaffold(Identity)).CanonicalBytes);

    private static AnswerSnapshot Answers(string json) => new(1,
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);
}
