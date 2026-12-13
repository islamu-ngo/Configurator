using System.Text.Json;
using static Configurator.BuildCapture.CaptureArchive;
using static Configurator.BuildCapture.CaptureSession;

namespace Configurator.BuildCapture;

/// <summary>Reconstructs the completed graph from retained evidence without observing or executing product work.</summary>
internal sealed class CapturedGraphVerifier(CaptureArchive archive, SessionConfiguration configuration)
{
    internal BuildInputs Assemble()
    {
        Require(configuration.RepositoryNamespace.SequenceEqual(
            SnapshotRepositoryNamespace(Path.Combine(path1: archive.Frozen, path2: "repo")), StringComparer.Ordinal), "CAPTURE_NAMESPACE_MISMATCH");
        var entries = Directory.EnumerateFiles(path: Path.Combine(path1: archive.Root, path2: "private/events"), searchPattern: "*.json")
            .Select(path => JsonSerializer.Deserialize<Observation>(File.ReadAllBytes(path), CaptureJson.Options)
                ?? throw new CaptureException("CAPTURE_RECORD_INVALID")).ToArray();
        ValidateGraphBoundaries(entries);
        var targets = ValidateTargets(entries);
        var invocations = ValidateInvocations(entries, targets);
        var jsonSettings = ValidateJsonReceipts(entries, invocations);
        var movedInputs = entries.Where(entry => entry.Operation == "moved").Select(entry =>
            entry.Value!.Value.Deserialize<CapturedMove>(CaptureJson.Options) ?? throw new CaptureException("CAPTURE_MOVE_INVALID"))
            .OrderBy(move => move.Invocation, StringComparer.Ordinal).ThenBy(move => move.SourcePath, StringComparer.Ordinal).ToArray();
        var retiredInputs = entries.Where(entry => entry.Operation == "retired").Select(entry =>
            entry.Value!.Value.Deserialize<CapturedRetirement>(CaptureJson.Options) ?? throw new CaptureException("CAPTURE_RETIREMENT_INVALID"))
            .OrderBy(retirement => retirement.Id, StringComparer.Ordinal).ToArray();
        ValidateGenerations(entries, invocations, targets, movedInputs, retiredInputs);
        var inputs = ValidateInputs(entries);
        var settings = ValidateSettings(entries, jsonSettings, inputs);
        var outputs = ValidateOutputs(movedInputs);
        var projection = inputs.Where(input => input.Path.StartsWith("repo/", StringComparison.Ordinal)
            && !input.Path.StartsWith("repo/tests/", StringComparison.Ordinal)
            && !input.Path.Contains("/tests/", StringComparison.Ordinal)).ToArray();
        string sourceDigest = Hash(Canonical(inputs.Where(input => input.Kind is not ("recipe" or "tool")).ToArray()));
        string recipeDigest = Hash(Canonical(new
        {
            sdkVersion = SdkVersion,
            workloadVersion = WorkloadVersion,
            inputs = inputs.Where(input => input.Kind is "recipe" or "tool").ToArray(),
            settings,
            invocations,
            targets,
            movedInputs,
            retiredInputs
        }));
        return new()
        {
            SchemaVersion = "0.0.1",
            SdkVersion = SdkVersion,
            WorkloadVersion = WorkloadVersion,
            Project = "repo/" + configuration.Project,
            Target = configuration.Target,
            Inputs = inputs,
            Settings = settings,
            Outputs = outputs,
            ProductSourceProjection = projection,
            ProductSourceInputsDigest = sourceDigest,
            BuildRecipeDigest = recipeDigest,
            Invocations = invocations,
            Targets = targets,
            RepositoryNamespace = configuration.RepositoryNamespace,
            MovedInputs = movedInputs,
            RetiredInputs = retiredInputs
        };
    }

    internal BuildInputs Verify(string? repositoryNames = null)
    {
        Unlinked(Path.Combine(path1: archive.Root, path2: "capture.json"));
        Unlinked(Path.Combine(path1: archive.Root, path2: "capture.sha256"));
        byte[] bytes = File.ReadAllBytes(Path.Combine(path1: archive.Root, path2: "capture.json"));
        Require(File.ReadAllText(Path.Combine(path1: archive.Root, path2: "capture.sha256")) == Hash(bytes), "CAPTURE_SEAL_MISMATCH");
        var capture = JsonSerializer.Deserialize<BuildInputs>(bytes, CaptureJson.Options)
            ?? throw new CaptureException("CAPTURE_RECORD_INVALID");
        ValidateRepositoryNamespace(capture.RepositoryNamespace);
        Require(capture.MovedInputs is not null && capture.RetiredInputs is not null
            && capture.MovedInputs.Length + capture.RetiredInputs.Length <= MaximumRepositoryNames, "CAPTURE_LIFECYCLE_LIMIT");
        Require(capture.RepositoryNamespace.SequenceEqual(configuration.RepositoryNamespace, StringComparer.Ordinal),
            "CAPTURE_NAMESPACE_MISMATCH");
        if (repositoryNames is not null)
        {
            Unlinked(repositoryNames);
            using var namesStream = new FileStream(repositoryNames, FileMode.Open, FileAccess.Read, FileShare.Read);
            Require(namesStream.Length is > 0 and <= MaximumRepositoryNamesBytes,
                "CAPTURE_NAMESPACE_LIMIT");
            byte[] namesBytes = new byte[(int)namesStream.Length];
            namesStream.ReadExactly(namesBytes);
            Require(namesStream.ReadByte() == -1, "CAPTURE_NAMESPACE_LIMIT");
            using var document = JsonDocument.Parse(StrictUtf8.GetString(namesBytes));
            Require(document.RootElement.ValueKind == JsonValueKind.Array, "CAPTURE_NAMESPACE_INVALID");
            var names = document.RootElement.EnumerateArray().Take(MaximumRepositoryNames + 1)
                .Select(name => name.ValueKind == JsonValueKind.String ? name.GetString()!
                    : throw new CaptureException("CAPTURE_NAMESPACE_INVALID")).ToArray();
            ValidateRepositoryNamespace(names);
            Require(names.Where(name => RepositoryInput(name["repo/".Length..]))
                .SequenceEqual(capture.RepositoryNamespace, StringComparer.Ordinal), "CAPTURE_CANDIDATE_NAMESPACE_MISMATCH");
        }
        Require(Canonical(capture).AsSpan().SequenceEqual(bytes), "CAPTURE_RECORD_INVALID");
        Require(Canonical(Assemble()).AsSpan().SequenceEqual(bytes), "CAPTURE_CLOSURE_MISMATCH");
        foreach (var input in capture.Inputs.Concat(capture.Outputs))
        {
            string path = input.Path.StartsWith("generated/", StringComparison.Ordinal)
                ? Path.Combine(path1: archive.Frozen, path2: input.Path) : archive.Resolve(input.Path);
            CheckFile(path, input);
        }
        return capture;
    }

    private static void ValidateGraphBoundaries(Observation[] entries)
    {
        Require(entries.Any(entry => entry.Operation == "finished")
            && entries.All(entry => entry.Operation is "input" or "setting" or "expected" or "started" or "finished" or "task" or "consumer"
                or "invocation-started" or "invocation-freeze" or "invocation-finished" or "generation" or "target-event"
                or "moved" or "retired" or "json-factory-barrier" or "json-factory-outcome"),
            "CAPTURE_GRAPH_INCOMPLETE");
        foreach (var graph in entries.Where(entry => entry.Operation is "expected" or "started" or "finished")
            .GroupBy(entry => entry.Path, StringComparer.Ordinal))
            Require(graph.Count(entry => entry.Operation == "expected") == 1
                && graph.Count(entry => entry.Operation == "started") == 1
                && graph.Count(entry => entry.Operation == "finished") == 1, "CAPTURE_SUBPROCESS_MISSING");
        foreach (var consumer in entries.Where(entry => entry.Operation is "task" or "consumer")
            .GroupBy(entry => (entry.Path, entry.Kind)))
            Require(consumer.Count(entry => entry.Operation == "task") == consumer.Count(entry => entry.Operation == "consumer"),
                "CAPTURE_CONSUMER_BOUNDARY_MISSING");
    }

    private static CapturedTarget[] ValidateTargets(Observation[] entries)
    {
        var targets = entries.Where(entry => entry.Operation == "target-event")
            .Select(entry =>
            {
                var target = entry.Value?.Deserialize<CapturedTarget>(CaptureJson.Options)
                    ?? throw new CaptureException("CAPTURE_TARGET_INVALID");
                Require(target.Id == entry.Path, "CAPTURE_TARGET_INVALID");
                return target;
            })
            .OrderBy(target => target.Id, StringComparer.Ordinal).ThenBy(target => target.Outcome, StringComparer.Ordinal)
            .ThenBy(target => target.Reason, StringComparer.Ordinal).ToArray();
        foreach (var target in targets.Where(target => target.Outcome != "skipped")
            .GroupBy(target => (target.Id, target.Project, target.Target)))
            Require(target.Count() == 2 && target.Count(item => item.Outcome == "started") == 1
                && target.Count(item => item.Outcome == "succeeded") == 1, "CAPTURE_TARGET_INCOMPLETE");
        return targets;
    }

    private static CapturedInvocation[] ValidateInvocations(Observation[] entries, CapturedTarget[] targets)
    {
        var invocations = entries.Where(entry => entry.Operation.StartsWith("invocation-", StringComparison.Ordinal))
            .GroupBy(entry => entry.Path, StringComparer.Ordinal).Select(group =>
            {
                var started = group.Where(entry => entry.Operation == "invocation-started").ToArray();
                var finished = group.Where(entry => entry.Operation == "invocation-finished").ToArray();
                Require(started.Length == 1 && finished.Length == 1, "CAPTURE_INVOCATION_INCOMPLETE");
                var invocation = finished[0].Value!.Value.Deserialize<CapturedInvocation>(CaptureJson.Options)
                    ?? throw new CaptureException("CAPTURE_INVOCATION_INVALID");
                var parameters = group.Where(entry => entry.Operation == "invocation-freeze")
                    .Select(entry => entry.Value!.Value.Deserialize<CapturedParameter>(CaptureJson.Options)
                        ?? throw new CaptureException("CAPTURE_PARAMETER_INVALID"))
                    .OrderBy(parameter => parameter.Name, StringComparer.Ordinal).ToArray();
                Require(invocation.Id == group.Key && invocation.Succeeded
                    && targets.Any(target => target.Id == invocation.Id[..invocation.Id.LastIndexOf('/')]
                        && target.Project == invocation.Project && target.Target == invocation.Target && target.Outcome == "started")
                    && parameters.Select(parameter => parameter.Name).Distinct(StringComparer.Ordinal).Count() == parameters.Length
                    && Hash(Canonical(parameters)) == invocation.Receipt
                    && Canonical(parameters).AsSpan().SequenceEqual(Canonical(invocation.Parameters))
                    && Canonical(new { invocation.Project, invocation.Target, invocation.Task, invocation.Assembly, invocation.Recipe })
                        .AsSpan().SequenceEqual(Canonical(started[0].Value!.Value)), "CAPTURE_INVOCATION_RECEIPT_INVALID");
                if (invocation.Task == SdkInformationProfile.Name)
                    SdkInformationProfile.Validate(invocation);
                return invocation;
            }).OrderBy(invocation => invocation.Id, StringComparer.Ordinal).ToArray();
        foreach (var child in entries.Where(entry => entry.Operation == "expected" && entry.Name is not null))
            Require(invocations.Any(invocation => invocation.Id == child.Name && invocation.Task == "BuildCaptureTask"
                && invocation.Id.StartsWith(child.Project + "/", StringComparison.Ordinal)), "CAPTURE_CHILD_HOST_UNBOUND");
        return invocations;
    }

    private static List<BuildSetting> ValidateJsonReceipts(Observation[] entries, CapturedInvocation[] invocations)
    {
        var jsonSettings = new List<BuildSetting>();
        var jsonTokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in entries.Where(entry => entry.Operation is "json-factory-barrier" or "json-factory-outcome")
            .GroupBy(entry => entry.Path, StringComparer.Ordinal))
        {
            var barriers = group.Where(entry => entry.Operation == "json-factory-barrier").ToArray();
            var outcomes = group.Where(entry => entry.Operation == "json-factory-outcome").ToArray();
            var invocation = invocations.SingleOrDefault(value => value.Id == group.Key)
                ?? throw new CaptureException("CAPTURE_JSON_RECEIPT_INCOMPLETE");
            var profile = PinnedJsonProfile.Find(invocation.Task)
                ?? throw new CaptureException("CAPTURE_JSON_RECEIPT_INCOMPLETE");
            Require(barriers.Length == 1 && outcomes.Length == 1, "CAPTURE_JSON_RECEIPT_INCOMPLETE");
            var barrier = barriers[0].Value!.Value.Deserialize<JsonFactoryBarrier>(CaptureJson.Options)!;
            var outcome = outcomes[0].Value!.Value.Deserialize<JsonFactoryOutcome>(CaptureJson.Options)!;
            Require(barrier.Id == group.Key && outcome.Id == group.Key && outcome.Token == barrier.Token
                && Guid.TryParseExact(input: barrier.Token, format: "N", out _) && jsonTokens.Add(barrier.Token)
                && barrier.Thread > 0 && barrier.Context != "none" && outcome.Succeeded
                && invocation!.Assembly.Path == "capture-tool/" + TaskFile
                && Canonical(barrier.Parameters).AsSpan().SequenceEqual(Canonical(invocation.Parameters))
                && barrier.Parameters.Select(value => (value.Name, value.Type)).SequenceEqual(
                    profile.Contract("").Parameters.Select(value => (value.Name, value.Type)))
                && barrier.Parameters.Single(value => value.Name == "JsonFilePath").Inputs.SequenceEqual([barrier.Input])
                && barrier.Parameters.Where(value => value.Name != "JsonFilePath").All(value => value.Inputs.Length == 0)
                && barrier.Tools.Select(tool => tool.Path).Distinct(StringComparer.Ordinal).Count() == barrier.Tools.Length
                && barrier.Tools.Any(tool => tool.Path == PinnedJsonProfile.Assembly && tool.Sha256 == PinnedJsonProfile.AssemblyHash)
                && barrier.Tools.Any(tool => tool.Path == profile.Recipe && tool.Sha256 == profile.RecipeHash)
                && barrier.Tools.Contains(invocation.Assembly) && barrier.Tools.Contains(invocation.Recipe)
                && outcome.Outputs.Select(value => value.Name).SequenceEqual(profile.Outputs, StringComparer.Ordinal)
                && outcome.Outputs.All(value => value.Type == "Microsoft.Build.Framework.ITaskItem[]" && value.Inputs.Length == 0),
                "CAPTURE_JSON_RECEIPT_INVALID");
            jsonSettings.Add(new(Project: invocation.Project, Name: profile.Name + "." + group.Key,
                JsonSerializer.SerializeToElement(new
                {
                    factory = PinnedJsonProfile.Factory,
                    runtimeType = PinnedJsonProfile.RuntimeType,
                    parameterGroup = profile.GroupHash,
                    initialization = "absent",
                    assumption = "pinned-json-reader-no-output-path-consumption-or-independent-children",
                    barrier,
                    outcome
                }, CaptureJson.Options)));
        }
        Require(jsonSettings.Count == invocations.Count(value => PinnedJsonProfile.Find(value.Task) is not null),
            "CAPTURE_JSON_RECEIPT_INCOMPLETE");
        return jsonSettings;
    }

    private void ValidateGenerations(Observation[] entries, CapturedInvocation[] invocations, CapturedTarget[] targets,
        CapturedMove[] movedInputs, CapturedRetirement[] retiredInputs)
    {
        Require(movedInputs.Length + retiredInputs.Length <= MaximumRepositoryNames, "CAPTURE_LIFECYCLE_LIMIT");
        string[] disposed = movedInputs.Select(move => move.SourcePath).Concat(retiredInputs.Select(item => item.OutputPath)).ToArray();
        Require(disposed.Distinct(StringComparer.Ordinal).Count() == disposed.Length
            && movedInputs.Select(move => move.Invocation).Distinct(StringComparer.Ordinal).Count() == movedInputs.Length
            && retiredInputs.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == retiredInputs.Length,
            "CAPTURE_LIFECYCLE_DUPLICATE");
        foreach (var move in movedInputs) ValidateMove(move, invocations);
        foreach (var retirement in retiredInputs) ValidateRetirement(retirement, invocations, targets);
        foreach (string path in disposed)
            Require(entries.Any(entry => entry.Operation == "generation" && entry.Path == path), "CAPTURE_LIFECYCLE_ORPHAN");
        foreach (var generation in entries.Where(entry => entry.Operation == "generation")
            .GroupBy(entry => entry.Path, StringComparer.Ordinal))
        {
            var transformations = invocations.SelectMany(invocation => invocation.Transformations.Select(
                transformation => (Invocation: invocation, Transformation: transformation)))
                .Where(item => item.Transformation.Path == generation.Key).ToArray();
            foreach (var item in transformations)
                Require((item.Invocation.Task == "DefineStaticWebAssets" && item.Transformation.Parameter == "CacheManifestPath"
                        || item.Invocation.Task == "CompileAvaloniaXamlTask" && item.Transformation.Parameter is "AssemblyFile" or "RefAssemblyFile"
                        || item.Invocation.Task == "BuildCaptureTask" && item.Transformation.Parameter == "InventoryOutput"
                            && item.Invocation.Parameters.Any(parameter => parameter.Name == "Operation"
                                && parameter.Type == "System.String"
                                && parameter.Value.GetProperty("sha256").GetString() == Hash(Canonical<object>("frameworks"))))
                    && item.Transformation.After.Kind == "generated"
                    && item.Transformation.After.Path == "generated/versions/" + item.Transformation.After.Sha256
                        + "/" + generation.Key["generated/".Length..]
                    && (item.Transformation.Before is null
                        || item.Transformation.Before.Kind == "generated"
                            && item.Transformation.Before.Path == "generated/versions/" + item.Transformation.Before.Sha256
                                + "/" + generation.Key["generated/".Length..])
                    && item.Invocation.Parameters.Any(parameter => parameter.Name == item.Transformation.Parameter
                        && (item.Transformation.Before is null || parameter.Inputs.Contains(item.Transformation.Before))),
                    "CAPTURE_TRANSFORMATION_UNADMITTED");
            var transitions = transformations.Select(item => item.Transformation)
                .Where(item => item.Before?.Sha256 != item.After.Sha256)
                .DistinctBy(item => (item.Before?.Sha256, item.After.Sha256)).ToArray();
            var hashes = generation.Select(entry => entry.Hash!).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            string terminal;
            if (transitions.Length == 0)
            {
                Require(hashes.Count == 1, "CAPTURE_CONSUMED_INPUT_MUTATED");
                terminal = hashes.Single();
            }
            else
            {
                var next = transitions.GroupBy(item => item.Before?.Sha256 ?? "", StringComparer.Ordinal).ToArray();
                Require(next.All(group => group.Count() == 1), "CAPTURE_GENERATION_BRANCH");
                var after = transitions.Select(item => item.After.Sha256).ToHashSet(StringComparer.Ordinal);
                string[] roots = next.Select(group => group.Key).Where(hash => !after.Contains(hash)).ToArray();
                Require(roots.Length == 1, "CAPTURE_GENERATION_CHAIN");
                terminal = roots[0];
                var visited = new HashSet<string>(StringComparer.Ordinal);
                if (terminal.Length != 0) visited.Add(terminal);
                while (next.SingleOrDefault(group => group.Key == terminal) is { } step)
                {
                    terminal = step.Single().After.Sha256;
                    Require(visited.Add(terminal), "CAPTURE_GENERATION_CYCLE");
                }
                Require(visited.SetEquals(hashes), "CAPTURE_GENERATION_CHAIN");
            }
            string live = archive.Resolve(generation.Key);
            var disposition = movedInputs.Where(move => move.SourcePath == generation.Key).Select(move => move.Source)
                .Concat(retiredInputs.Where(item => item.OutputPath == generation.Key).Select(item => item.Source)).SingleOrDefault();
            if (disposition is null)
                Require(File.Exists(live) && FileHash(live) == terminal, "CAPTURE_GENERATED_INPUT_MUTATED");
            else
                Require(disposition.Sha256 == terminal && LifecycleAbsent(live),
                    "CAPTURE_LIFECYCLE_TERMINAL_INVALID");
        }
    }

    private FileIdentity[] ValidateInputs(Observation[] entries)
    {
        return entries.Where(entry => entry.Operation == "input").GroupBy(entry => entry.Path, StringComparer.Ordinal)
            .Select(group =>
            {
                Require(group.Select(entry => entry.Hash).Distinct(StringComparer.Ordinal).Count() == 1,
                    "CAPTURE_CONSUMED_INPUT_MUTATED");
                var first = group.OrderBy(entry => entry.Kind switch
                {
                    "tool" => 0,
                    "recipe" => 1,
                    "legal" => 2,
                    "compiler" => 3,
                    "generator" => 4,
                    "generated" => 5,
                    "dependency" => 6,
                    "asset" => 7,
                    _ => throw new CaptureException("CAPTURE_CATEGORY_UNSUPPORTED")
                }).First();
                var identity = new FileIdentity(first.Path, first.Length, first.Hash!, first.Kind);
                string current = archive.Resolve(identity.Path);
                if (identity.Path.StartsWith("generated/", StringComparison.Ordinal))
                {
                    CheckFile(Path.Combine(path1: archive.Frozen, path2: identity.Path), identity);
                    if (File.Exists(current)) CheckFile(current, identity);
                }
                else CheckFile(current, identity);
                if (identity.Path.StartsWith("repo/", StringComparison.Ordinal))
                    CheckFile(Path.Combine(path1: archive.Work, path2: identity.Path[5..]), identity);
                else if (identity.Path.StartsWith("package/", StringComparison.Ordinal))
                    CheckFile(Path.Combine(path1: archive.Root, path2: "work", path3: identity.Path), identity);
                else if (identity.Path.StartsWith("external-store/", StringComparison.Ordinal))
                    CheckFile(Path.Combine(path1: archive.Root, path2: "work", path3: identity.Path), identity);
                return identity;
            }).OrderBy(entry => entry.Path, StringComparer.Ordinal).ToArray();
    }

    private static BuildSetting[] ValidateSettings(Observation[] entries, List<BuildSetting> jsonSettings, FileIdentity[] inputs)
    {
        foreach (var setting in jsonSettings)
        {
            var barrier = setting.Value.GetProperty("barrier").Deserialize<JsonFactoryBarrier>(CaptureJson.Options)!;
            Require(barrier.Tools.Append(barrier.Input).All(bound => inputs.Any(input => input.Path == bound.Path
                && input.Length == bound.Length && input.Sha256 == bound.Sha256)), "CAPTURE_JSON_TOOL_RECEIPT_MISSING");
        }
        var settings = entries.Where(entry => entry.Operation == "setting")
            .Select(entry => new BuildSetting(entry.Project!, entry.Name!, entry.Value!.Value))
            .Concat(jsonSettings)
            .DistinctBy(entry => Hash(Canonical(entry)))
            .OrderBy(entry => entry.Project, StringComparer.Ordinal).ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .ThenBy(entry => entry.Value.GetRawText(), StringComparer.Ordinal).ToArray();
        foreach (string project in settings.Where(setting => setting.Name == "MapSourceRoots.contract")
            .Select(setting => setting.Project).Distinct(StringComparer.Ordinal))
            Require(settings.Any(setting => setting.Project == project && setting.Name == "Csc.PathMap"),
                "CAPTURE_MAP_COMPILER_BINDING_MISSING");
        return settings;
    }

    private FileIdentity[] ValidateOutputs(CapturedMove[] movedInputs)
    {
        // Only actual build outputs are retained. Stale source obj/bin trees never entered archive.Work.
        var outputs = Directory.EnumerateFiles(path: archive.Work, searchPattern: "*", SearchOption.AllDirectories)
            .Where(path => path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "artifacts")
                && !File.Exists(Path.Combine(path1: archive.Frozen, path2: "repo", path3: Path.GetRelativePath(relativeTo: archive.Work, path: path))))
            .Select(path => new FileIdentity("generated/repo/" + Path.GetRelativePath(relativeTo: archive.Work, path: path).Replace(oldChar: '\\', newChar: '/'),
                new FileInfo(path).Length, Sha256: FileHash(path), Kind: "output"))
            .OrderBy(entry => entry.Path, StringComparer.Ordinal).ToArray();
        foreach (var move in movedInputs)
            Require(outputs.Any(output => output.Path == move.DestinationPath && output.Sha256 == move.Destination.Sha256
                && output.Length == move.Destination.Length), "CAPTURE_MOVE_PAYLOAD_MISSING");
        foreach (var original in Directory.EnumerateFiles(path: Path.Combine(path1: archive.Frozen, path2: "repo"), searchPattern: "*", SearchOption.AllDirectories))
        {
            string working = Path.Combine(path1: archive.Work, path2: Path.GetRelativePath(relativeTo: Path.Combine(path1: archive.Frozen, path2: "repo"), path: original));
            Require(File.Exists(working) && FileHash(original) == FileHash(working), "CAPTURE_ORIGINAL_MUTATED");
        }
        return outputs;
    }

    private static bool LifecycleAlias(string path) => path is not null && path.Length <= MaximumRepositoryNameLength
        && !path.Contains('\\', StringComparison.Ordinal) && Relative(path);

    private void ValidateMove(CapturedMove move, CapturedInvocation[] invocations)
    {
        Require(LifecycleAlias(move.SourcePath) && LifecycleAlias(move.DestinationPath)
            && move.Invocation is { Length: > 0 and <= 512 }
            && move.Recipe == archive.OriginalRecipe("eng/configurator/Configurator.Release.proj"), "CAPTURE_MOVE_INVALID");
        var invocation = invocations.SingleOrDefault(item => item.Id == move.Invocation)
            ?? throw new CaptureException("CAPTURE_MOVE_INVOCATION_INVALID");
        Require(invocation.Succeeded && invocation.Task == "Move" && invocation.Target == "PublishConfigurator"
            && invocation.Recipe == move.Recipe
            && invocation.Assembly.Path == "sdk/sdk/" + SdkVersion + "/Microsoft.Build.Tasks.Core.dll",
            "CAPTURE_MOVE_INVOCATION_INVALID");
        string? sourcePrefix = null;
        string? destinationPrefix = null;
        foreach (var pair in new[]
        {
            (Surface: "cli", Assembly: "Configurator.Cli", Executable: "islamu-configurator"),
            (Surface: "terminal", Assembly: "Configurator.Terminal", Executable: "islamu-configurator-terminal"),
            (Surface: "desktop", Assembly: "Configurator.Desktop", Executable: "islamu-configurator-desktop")
        })
        {
            string directory = "generated/repo/artifacts/configurator/" + pair.Surface + "/";
            if (!move.SourcePath.StartsWith(directory, StringComparison.Ordinal)) continue;
            string tail = move.SourcePath[directory.Length..];
            int separator = tail.IndexOf('/', StringComparison.Ordinal);
            Require(separator is > 0 and <= 128 && tail[..separator].All(character =>
                char.IsAsciiLetterOrDigit(character) || character == '-'), "CAPTURE_MOVE_PAIRING_INVALID");
            string extension = tail[..separator].StartsWith("win-", StringComparison.Ordinal) ? ".exe" : "";
            sourcePrefix = directory + tail[..separator] + "/" + pair.Assembly + extension;
            destinationPrefix = directory + tail[..separator] + "/" + pair.Executable + extension;
            break;
        }
        Require(move.SourcePath == sourcePrefix && move.DestinationPath == destinationPrefix
            && move.Source.Path == "generated/versions/" + move.Source.Sha256 + "/" + move.SourcePath["generated/".Length..]
            && move.Destination.Path == "generated/versions/" + move.Destination.Sha256 + "/" + move.DestinationPath["generated/".Length..]
            && move.Source.Sha256 == move.Destination.Sha256 && move.Source.Length == move.Destination.Length,
            "CAPTURE_MOVE_PAIRING_INVALID");
        foreach (var pair in new[] { (Name: "SourceFiles", Path: move.SourcePath), (Name: "DestinationFiles", Path: move.DestinationPath) })
        {
            var parameter = invocation.Parameters.SingleOrDefault(item => item.Name == pair.Name)
                ?? throw new CaptureException("CAPTURE_MOVE_PAIRING_INVALID");
            Require(parameter.Type == "Microsoft.Build.Framework.ITaskItem[]"
                && parameter.Value.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Array
                && paths.GetArrayLength() == 1 && paths[0].GetString() == pair.Path, "CAPTURE_MOVE_PAIRING_INVALID");
            if (pair.Name == "SourceFiles")
                Require(parameter.Inputs.Contains(move.Source), "CAPTURE_MOVE_VERSION_INVALID");
        }
        CheckFile(Path.Combine(path1: archive.Frozen, path2: move.Source.Path), move.Source);
        CheckFile(Path.Combine(path1: archive.Frozen, path2: move.Destination.Path), move.Destination);
        Require(LifecycleAbsent(archive.Resolve(move.SourcePath)), "CAPTURE_MOVE_SOURCE_RECREATED");
        CheckFile(archive.Resolve(move.DestinationPath), move.Destination);
    }

    private void ValidateRetirement(CapturedRetirement retirement, CapturedInvocation[] invocations, CapturedTarget[] targets)
    {
        Require(Guid.TryParseExact(input: retirement.Id, format: "N", out _) && retirement.Id == retirement.QueryGraph
            && retirement.GeneratorInvocation is { Length: > 0 and <= 512 }
            && retirement.Surface is "cli" or "terminal" or "desktop"
            && LifecycleAlias(retirement.OutputPath) && retirement.OutputPath.StartsWith("generated/tmp/configurator-contract-", StringComparison.Ordinal)
            && retirement.Recipe == archive.OriginalRecipe("eng/configurator/GenerateConfiguratorRatchets.cs"),
            "CAPTURE_RETIREMENT_INVALID");
        var query = archive.ReadLifecycle<ContractQueryReceipt>(@group: "queries", id: retirement.QueryGraph);
        var generator = archive.ReadLifecycle<GeneratorReceipt>(@group: "generators", id: query.GeneratorId);
        Require(query.Succeeded && query.QueryGraph == retirement.QueryGraph
            && query.GeneratorInvocation == retirement.GeneratorInvocation && query.Surface == retirement.Surface
            && query.OutputPath == retirement.OutputPath
            && query.CaptureRoot is { Length: > 0 and <= 4096 } && Path.IsPathFullyQualified(query.CaptureRoot)
            && Path.GetFullPath(query.CaptureRoot) == query.CaptureRoot
            && query.PhysicalOutput == Path.Combine(path1: query.CaptureRoot, path2: "private", path3: retirement.OutputPath["generated/".Length..])
            && query.Source == retirement.Source && query.Recipe == retirement.Recipe
            && generator.Id == query.GeneratorId && generator.Invocation == retirement.GeneratorInvocation
            && generator.Succeeded == true && generator.Recipe == retirement.Recipe
            && archive.ReadLifecycle<CapturedRetirement>(@group: "retired", id: retirement.Id) == retirement
            && retirement.Source.Path == "generated/versions/" + retirement.Source.Sha256 + "/" + retirement.OutputPath["generated/".Length..],
            "CAPTURE_RETIREMENT_INVALID");
        var invocation = invocations.SingleOrDefault(item => item.Id == retirement.GeneratorInvocation)
            ?? throw new CaptureException("CAPTURE_RETIREMENT_INVOCATION_INVALID");
        Require(invocation.Succeeded && invocation.Task == "BuildCaptureTask"
            && invocation.Parameters.Any(parameter => parameter.Name == "Operation" && parameter.Type == "System.String"
                && parameter.Value.TryGetProperty("sha256", out var hash)
                && hash.GetString() == Hash(Canonical<object>("ratchets")))
            && targets.Any(target => target.Id.StartsWith(retirement.QueryGraph + "/", StringComparison.Ordinal)
                && target.Project == "repo/eng/configurator/Configurator.Release.proj"
                && target.Target == "WriteConfiguratorReleaseContract" && target.Outcome == "succeeded"),
            "CAPTURE_RETIREMENT_INVOCATION_INVALID");
        CheckFile(archive.Resolve(generator.Executable.Path), generator.Executable);
        CheckFile(Path.Combine(path1: archive.Frozen, path2: retirement.Source.Path), retirement.Source);
        Require(LifecycleAbsent(archive.Resolve(retirement.OutputPath)), "CAPTURE_RETIRED_INPUT_RECREATED");
    }
}
