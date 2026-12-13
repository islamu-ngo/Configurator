using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Artifacts.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Profiles;

namespace Configurator.Cli.Tests;

[NotInParallel("profile-container")]
internal sealed partial class CliProfileCommandTests
{
    private static readonly string[] ExpectedOperations =
        ["adopt", "diff", "inspect", "list", "recovery-check", "save", "slots", "unlock", "upgrade-plan"];

    [Test]
    public async Task ProfileHelpExposesTheClosedOperationalVocabularyWithoutReadingInputs()
    {
        var io = new CliFixture();

        CliExitCode exit = await io.RunAsync("profile", "--help", "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        using JsonDocument document = JsonDocument.Parse(io.StandardOutput);
        string[] operations = document.RootElement.GetProperty("help").GetProperty("commands")
            .EnumerateArray().Select(item => item.GetString()!).Order(StringComparer.Ordinal).ToArray();
        await Assert.That(operations).IsEquivalentTo(ExpectedOperations);
        await Assert.That(io.MaximumRead).IsEqualTo(0);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task CompetingAnswerAndPassphraseStdinIsRejectedBeforeReading()
    {
        var io = new CliFixture();

        CliExitCode exit = await io.RunAsync("profile", "save", "--store", "/synthetic/profile-store",
            "--definition", "definition.json", "--input", "-", "--mode", "import-upgrade-only",
            "--environment-context", "synthetic-environment", "--passphrase-stdin", "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Code(io)).IsEqualTo("stdin-conflict");
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    public async Task DeviceOnlySaveRequiresExplicitAcknowledgementBeforeAnyNativeOperation()
    {
        var io = new CliFixture();

        CliExitCode exit = await io.RunAsync("profile", "save", "--store", "/synthetic/profile-store",
            "--definition", "definition.json", "--input", "answers.json",
            "--mode", "import-upgrade-only", "--environment-context", "synthetic-environment", "--device", "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Code(io)).IsEqualTo("device-only-acknowledgement-required");
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    [Arguments("--cipher", "unsupported-cipher")]
    [Arguments("--kdf", "unsupported-kdf")]
    public async Task UnsupportedProfileIdentifiersAreRejectedBeforeInput(string option, string value)
    {
        var io = new CliFixture();

        CliExitCode exit = await io.RunAsync("profile", "save", "--store", "/synthetic/profile-store",
            "--definition", "definition.json", "--input", "answers.json",
            "--mode", "import-upgrade-only", "--environment-context", "synthetic-environment",
            "--passphrase-stdin", option, value, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Code(io)).IsEqualTo("profile-policy-unsupported");
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ConflictingCredentialChannelsNeverEchoPrivateArguments(bool machine)
    {
        var io = new CliFixture();
        const string privatePath = "/synthetic/private-key-path-sentinel";
        string[] mode = machine ? ["--machine"] : ["--text"];

        CliExitCode exit = await io.RunAsync(["profile", "unlock", "--input", "profile.cfgvault",
            "--passphrase-stdin", "--passphrase-file", privatePath, .. mode]).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(io.MaximumRead).IsEqualTo(0);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(privatePath);
        await Assert.That(Encoding.UTF8.GetString(io.StandardError)).DoesNotContain(privatePath);
        if (machine) await Assert.That(Code(io)).IsEqualTo("passphrase-input-conflict");
        else await Assert.That(io.StandardOutput.Length).IsEqualTo(0);
    }

    [Test]
    [Arguments("--passphrase")]
    [Arguments("--passphrase-env")]
    public async Task InlineAndEnvironmentCredentialOptionsAreNotPublicChannels(string option)
    {
        var io = new CliFixture();
        const string sentinel = "synthetic-secret-value-sentinel";

        CliExitCode exit = await io.RunAsync("profile", "unlock", "--input", "profile.cfgvault",
            option, sentinel, "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).DoesNotContain(sentinel);
        await Assert.That(Encoding.UTF8.GetString(io.StandardError)).DoesNotContain(sentinel);
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    public async Task AdoptionRejectsPlaintextStandardOutputBeforeUnlock()
    {
        var io = new CliFixture();

        CliExitCode exit = await io.RunAsync("profile", "adopt", "--input", "profile.cfgvault",
            "--definition", "definition.json", "--artifact", "config", "--output", "-",
            "--passphrase-stdin", "--machine").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Usage);
        await Assert.That(Code(io)).IsEqualTo("restricted-stdout");
        await Assert.That(io.MaximumRead).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PortableUnlockUsesBoundedSecretInputAndEmitsOnlySafeStatus(bool machine)
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        var error = new CliFixture();
        var input = new TrackingInput(io);
        CliExitCode exit = await Run(output: io, error: error, input, "profile", "unlock", "--input", "profile.cfgvault",
            "--passphrase-file", "private-passphrase-path-sentinel", machine ? "--machine" : "--text").ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        await Assert.That(input.Bounds["private-passphrase-path-sentinel"]).IsEqualTo(1024);
        await Assert.That(input.CredentialCopies.All(bytes => bytes.Span.IndexOfAnyExcept((byte)0) < 0)).IsTrue();
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("profile-unlocked-status-only");
        if (machine) await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    [Arguments("oversized")]
    [Arguments("invalid-utf8")]
    [Arguments("wrong")]
    public async Task CredentialFailuresNeverDiscloseInputsOrPaths(string scenario)
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        io.Files["private-passphrase-path-sentinel"] = scenario switch
        {
            "oversized" => new byte[1025],
            "invalid-utf8" => [0xff],
            _ => "wrong-private-passphrase-sentinel"u8.ToArray()
        };
        var error = new CliFixture();
        CliExitCode exit = await Run(output: io, error: error, io, "profile", "unlock", "--input", "profile.cfgvault",
            "--passphrase-file", "private-passphrase-path-sentinel", "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Data);
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(io.Files.ContainsKey("target.json")).IsFalse();
    }

    [Test]
    public async Task BlindAdoptionWritesRetainedSecretsOnlyThroughRestrictedDestination()
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        var error = new CliFixture();
        CliExitCode exit = await Run(output: io, error: error, io, "profile", "adopt", "--input", "profile.cfgvault",
            "--definition", "definition.json", "--artifact", "config", "--output", "target.json",
            "--passphrase-file", "private-passphrase-path-sentinel", "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        using JsonDocument artifact = JsonDocument.Parse(io.Files["target.json"]);
        await Assert.That(artifact.RootElement.GetProperty("name").GetString()).IsEqualTo("private-answer-marker");
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        JsonObject malformed = JsonNode.Parse(io.StandardOutput)!.AsObject();
        JsonObject malformedArtifact = malformed["artifacts"]![0]!.AsObject();
        malformedArtifact["digest"] = ArtifactDigest.Compute(io.Files["target.json"]).Value;
        byte[] malformedReceipt = Encoding.UTF8.GetBytes(malformed.ToJsonString() + "\n");
        await Assert.That(CliMachineContractVerifier.Validate(malformedReceipt))
            .Contains("machine-profile-artifact-digest");

        // Evaluate the generated conditional's prohibited required-field combination against
        // this actual malformed artifact. This checks the generated digest constraint only.
        JsonObject schema = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        JsonObject digestRule = schema["allOf"]!.AsArray().OfType<JsonObject>()
            .Single(rule => rule["then"]?["properties"]?["artifacts"]?["items"]?["not"] is not null);
        JsonObject profileCondition = digestRule["if"]!["anyOf"]!.AsArray().OfType<JsonObject>()
            .Single(condition => condition["properties"]?["invocation"]?["properties"]?["commandFamily"]?["const"]
                ?.GetValue<string>() == "profile");
        await Assert.That(malformed["invocation"]!["commandFamily"]!.GetValue<string>()).IsEqualTo("profile");
        string operation = malformed["invocation"]!["operation"]!.GetValue<string>();
        await Assert.That(profileCondition["properties"]!["invocation"]!["properties"]!["operation"]!["enum"]!
            .AsArray().Select(value => value!.GetValue<string>())).Contains(operation);
        JsonArray forbiddenCombination = digestRule["then"]!["properties"]!["artifacts"]!["items"]!["not"]!["required"]!.AsArray();
        await Assert.That(forbiddenCombination.Select(value => value!.GetValue<string>())).IsEquivalentTo(["digest"]);
        await Assert.That(forbiddenCombination.All(value => malformedArtifact.ContainsKey(value!.GetValue<string>()))).IsTrue();
    }

    [Test]
    public async Task ConflictingHistoricalRevisionCannotAdoptRetainedAnswers()
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        io.Files["source.json"] = io.Files["definition.json"].ToArray();
        JsonNode target = JsonNode.Parse(io.Files["definition.json"])!;
        target["project"]!["name"] = "Changed same revision";
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(target.ToJsonString());
        var error = new CliFixture();
        CliExitCode exit = await Run(output: io, error: error, io, "profile", "adopt", "--input", "profile.cfgvault",
            "--definition", "definition.json", "--source-definition", "source.json",
            "--artifact", "config", "--output", "target.json",
            "--passphrase-file", "private-passphrase-path-sentinel", "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Data);
        await Assert.That(io.Files.ContainsKey("target.json")).IsFalse();
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("diff")]
    [Arguments("upgrade-plan")]
    public async Task PlanningReportsRevalidationWithoutExportingRetainedValues(string operation)
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        var error = new CliFixture();
        CliExitCode exit = await Run(output: io, error: error, io, "profile", operation, "--input", "profile.cfgvault",
            "--definition", "definition.json", "--passphrase-file", "private-passphrase-path-sentinel", "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        await Assert.That(Encoding.UTF8.GetString(io.StandardOutput)).Contains("profile-revalidation-required");
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task InspectionAndSlotsNeverClaimAuthenticationOrConsumeCredentials()
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        var error = new CliFixture();
        foreach (string operation in new[] { "inspect", "slots" })
        {
            var input = new TrackingInput(io);
            CliExitCode exit = await Run(output: io, error: error, input, "profile", operation, "--input", "profile.cfgvault", "--machine").ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(exit).IsEqualTo(CliExitCode.Success);
            await Assert.That(input.Bounds.ContainsKey("private-passphrase-path-sentinel")).IsFalse();
            string output = Encoding.UTF8.GetString(io.StandardOutput);
            await Assert.That(output).Contains("profile-container-unverified");
            await Assert.That(output).Contains("profile-a256gcm");
            await Assert.That(output).Contains("profile-pbkdf2-hmac-sha512-600000");
            await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task RestrictedTargetModeConsumesAnswersStdinOnce()
    {
        var io = new CliFixture();
        io.Files["-"] = io.Files["answers.json"];
        var error = new CliFixture();
        var input = new TrackingInput(io);
        CliExitCode exit = await Run(output: io, error: error, input, "profile", "save", "--mode", "unencrypted-target",
            "--definition", "definition.json", "--input", "-", "--artifact", "config",
            "--output", "target.json", "--machine").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(exit).IsEqualTo(CliExitCode.Success);
        await Assert.That(input.Reads.Count(path => path == "-")).IsEqualTo(1);
        await Assert.That(io.Files.ContainsKey("target.json")).IsTrue();
        await SafeSinks(output: io, error: error).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExecutablePassphraseStdinKeepsActualOutputAndErrorStreamsValueFree(bool wrongPassphrase)
    {
        var io = await EncryptedFixture().ConfigureAwait(continueOnCapturedContext: true);
        string root = Path.Combine(path1: Path.GetTempPath(), path2: "configurator-cli-stream-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(path1: root, path2: "private-profile-path-sentinel.cfgvault");
            await File.WriteAllBytesAsync(path, io.Files["profile.cfgvault"]).ConfigureAwait(continueOnCapturedContext: true);
            var start = new ProcessStartInfo(Path.Combine(path1: AppContext.BaseDirectory,
                path2: OperatingSystem.IsWindows() ? "Configurator.Cli.exe" : "Configurator.Cli"))
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in new[] { "profile", "unlock", "--input", path, "--passphrase-stdin", "--machine" })
                start.ArgumentList.Add(argument);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using Process process = Process.Start(start)!;
            try
            {
                Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.StandardInput.BaseStream.WriteAsync(wrongPassphrase
                    ? "wrong-private-passphrase-sentinel"u8.ToArray()
                    : io.Files["private-passphrase-path-sentinel"], timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: true);
                string output = await stdout.ConfigureAwait(continueOnCapturedContext: true);
                string error = await stderr.ConfigureAwait(continueOnCapturedContext: true);
                await Assert.That(process.ExitCode).IsEqualTo((int)(wrongPassphrase ? CliExitCode.Data : CliExitCode.Success));
                await Assert.That(error).IsEqualTo("");
                foreach (string sentinel in new[] { "private-answer-marker", "synthetic-portable-passphrase",
                    "wrong-private-passphrase-sentinel", path, root })
                    await Assert.That(output + error).DoesNotContain(sentinel);
                await Assert.That(CliMachineContractVerifier.Validate(Encoding.UTF8.GetBytes(output))).IsEmpty();
            }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task<CliFixture> EncryptedFixture(int revision = 1)
    {
        var io = new CliFixture();
        JsonNode definition = JsonNode.Parse(io.Files["definition.json"])!;
        definition["identity"]!["revision"] = revision;
        definition["configuration"]!["properties"]!["service.name"]!["x-configurator"]!["secret"] =
            JsonNode.Parse("""{"kind":"password","acquisition":"existing"}""");
        definition["configuration"]!["properties"]!["service.name"]!["x-configurator"]!["sensitivity"] = "secret";
        io.Files["definition.json"] = Encoding.UTF8.GetBytes(definition.ToJsonString());
        Definition admitted = DefinitionSourceCodec.ParseJson(io.Files["definition.json"]);
        AnswerSnapshot answers = AnswerSnapshotCodec.ParseJson(io.Files["answers.json"], 0);
        // Admit the fixture independently so parser rejection cannot stand in for custody evidence.
        await Assert.That(DefinitionValidator.Validate(admitted.Preparation, answers).IsReady).IsTrue();
        byte[] payload = ProfilePayloadCodec.Serialize(admitted, answers, ProfileProtectionMode.ImportUpgradeOnly,
            profileId: Guid.NewGuid(), snapshotId: Guid.NewGuid(), definitionSource: "synthetic", environmentContext: "synthetic-environment");
        try
        {
            using UnlockedProfile profile = ProfilePayloadCodec.Admit(payload);
            using var codec = new NativeProfileContainerCodec();
            using ProfileSealedSnapshot sealedProfile = await ProfileRecipientLifecycle.SealAsync(profile, codec,
                new ReadOnlyMemory<byte>[] { "synthetic-portable-passphrase"u8.ToArray() }).ConfigureAwait(continueOnCapturedContext: true);
            io.Files["profile.cfgvault"] = sealedProfile.CopyContainer();
            io.Files["private-passphrase-path-sentinel"] = "synthetic-portable-passphrase"u8.ToArray();
            return io;
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static Task<CliExitCode> Run(CliFixture output, CliFixture error, ICliInput input, params string[] arguments) =>
        new CliApplication(root => new LocalProfileVaultStore(root), () => new ForbiddenKeyring()).RunAsync(
            new(arguments, CliMode.Text, new(input, output: output, error: error, output.AuthoringFiles, maximumOutputBytes: 65_536, maximumBytes: output.MaximumBytes)));

    private static async Task SafeSinks(CliFixture output, CliFixture error)
    {
        foreach (byte[] sink in new[] { output.StandardOutput, error.StandardOutput })
        {
            string text = Encoding.UTF8.GetString(sink);
            await Assert.That(text).DoesNotContain("private-answer-marker");
            await Assert.That(text).DoesNotContain("synthetic-portable-passphrase");
            await Assert.That(text).DoesNotContain("different-portable-passphrase");
            await Assert.That(text).DoesNotContain("private-passphrase-path-sentinel");
            await Assert.That(text).DoesNotContain("wrong-private-passphrase-sentinel");
        }
    }

    private sealed class TrackingInput(ICliInput input) : ICliInput
    {
        internal Dictionary<string, int> Bounds { get; } = [];
        internal List<string> Reads { get; } = [];
        internal List<ReadOnlyMemory<byte>> CredentialCopies { get; } = [];
        public async ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
        {
            Bounds[path] = maximumBytes;
            Reads.Add(path);
            CliInputBuffer buffer = await input.ReadAsync(path, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
            if (path == "private-passphrase-path-sentinel") CredentialCopies.Add(buffer.Bytes);
            return buffer;
        }
    }

    private sealed class ForbiddenKeyring : IOsKeyringProvider
    {
        public ValueTask<OsKeyringResult> LookupAsync(Guid keyId, OsKeyringPurpose purpose, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("keyring-must-not-be-used");
        public ValueTask<OsKeyringResult> CreateAsync(OsKeyringPurpose purpose, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("keyring-must-not-be-used");
    }

    private sealed class CountingStore(string root) : IProfileVaultStore
    {
        private readonly LocalProfileVaultStore _store = new(root);
        internal int Writes { get; private set; }
        public ValueTask<IReadOnlyList<ProfileRevisionDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
            _store.ListAsync(cancellationToken);
        public ValueTask<byte[]> ReadAsync(ProfileRevisionDescriptor revision, CancellationToken cancellationToken = default) =>
            _store.ReadAsync(revision, cancellationToken);
        public Task<Configurator.Artifacts.ProtectedArtifactBundleResult> SaveAsync(Guid profileId, Guid snapshotId,
            ProfileFileKind kind, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Writes++;
            return _store.SaveAsync(profileId: profileId, snapshotId: snapshotId, kind, bytes, cancellationToken);
        }
    }

    private sealed class CountingKeyring : IOsKeyringProvider
    {
        internal int Creations { get; private set; }
        public ValueTask<OsKeyringResult> LookupAsync(Guid keyId, OsKeyringPurpose purpose, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("keyring-must-not-be-used");
        public ValueTask<OsKeyringResult> CreateAsync(OsKeyringPurpose purpose, CancellationToken cancellationToken = default)
        {
            Creations++;
            throw new InvalidOperationException("keyring-must-not-be-used");
        }
    }

    private static string? Code(CliFixture io)
    {
        using JsonDocument document = JsonDocument.Parse(io.StandardOutput);
        return document.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString();
    }
}
