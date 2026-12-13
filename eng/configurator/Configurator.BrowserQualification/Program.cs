using System.Globalization;

namespace Configurator.BrowserQualification;

/// <summary>
/// Unified Playwright and Chromium CDP qualification runner for published static Browser builds.
/// </summary>
internal static class Program
{
    internal static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or TimeoutException
            or Microsoft.Playwright.PlaywrightException or System.Text.Json.JsonException)
        {
            await Console.Error.WriteLineAsync($"QUALIFICATION_REJECTED reason={exception.GetType().Name}")
                .ConfigureAwait(continueOnCapturedContext: false);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (args is ["--self-test"])
            return QualificationSelfTest.Run();

        if (args is ["--standalone-env-schema", "--base-url", var standaloneUrl])
        {
            if (!Uri.TryCreate(standaloneUrl, UriKind.Absolute, out Uri? address)
                || address.Scheme != Uri.UriSchemeHttp || address.Host != "127.0.0.1"
                || address.UserInfo.Length != 0 || address.PathAndQuery != "/" || address.Fragment.Length != 0)
            {
                await Console.Error.WriteLineAsync("--standalone-env-schema requires a loopback HTTP origin (127.0.0.1).")
                    .ConfigureAwait(continueOnCapturedContext: false);
                return 64;
            }
            return await QualificationChecks.RunStandaloneEnvSchemaAsync(address).ConfigureAwait(continueOnCapturedContext: false);
        }

        if (!TryParseArguments(args, out CliOptions? options, out string? error))
        {
            await Console.Error.WriteLineAsync(error ?? "Invalid arguments.").ConfigureAwait(continueOnCapturedContext: false);
            await PrintUsageAsync().ConfigureAwait(continueOnCapturedContext: false);
            return 64;
        }

        if (options!.MeasureInteractive)
            return await RunInteractiveMeasurementAsync(options).ConfigureAwait(continueOnCapturedContext: false);

        return await RunQualificationAsync(options).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<int> RunQualificationAsync(CliOptions options)
    {
        QualificationReport report = await QualificationChecks.RunAllEnginesAsync(
            options.BaseUrl!,
            options.Engines,
            options.MinimumExpectedChecks).ConfigureAwait(continueOnCapturedContext: false);

        if (!string.IsNullOrWhiteSpace(options.OutputPath))
        {
            await WriteEvidenceAsync(path: options.OutputPath, contents: QualificationReceiptWriter.SerializeReport(report)).ConfigureAwait(continueOnCapturedContext: false);
        }

        if (report.Passed && !string.IsNullOrWhiteSpace(options.ReceiptOutputPath))
        {
            var identity = new ReceiptIdentity
            {
                ProductSourceInputsDigest = options.SourceDigest!,
                BuildRecipeDigest = options.BuildDigest!,
                PayloadDigest = options.PayloadDigest!,
                Commit = options.Commit!,
                DirtyInputsDigest = options.DirtyDigest,
                HostDigest = options.HostDigest!,
                TestRunnerRid = options.TestRunnerRid
            };
            string receiptJson = QualificationReceiptWriter.BuildSupportReceiptJson(report, identity);
            await WriteEvidenceAsync(path: options.ReceiptOutputPath, contents: receiptJson).ConfigureAwait(continueOnCapturedContext: false);
        }

        (bool passed, string? failureCode) = QualificationContract.ValidateRunGate(
            report,
            options.MinimumExpectedChecks,
            options.Engines);

        Console.WriteLine($"QUALIFICATION_SUMMARY passed={passed} engines={string.Join(",", options.Engines)} failure={failureCode ?? "none"}");
        return passed ? 0 : 1;
    }

    private static async Task<int> RunInteractiveMeasurementAsync(CliOptions options)
    {
        (string interactionJson, string qf01Json, bool qf01Passed) = await BenchmarkExecution.RunAsync(
            options.BaseUrl!,
            options.FixturesDirectory,
            options.FixtureDigest!,
            options.PayloadDigest!,
            options.HostDigest!,
            options.IncludeExtended).ConfigureAwait(continueOnCapturedContext: false);

        if (!string.IsNullOrWhiteSpace(options.InteractionOutputPath))
        {
            await WriteEvidenceAsync(path: options.InteractionOutputPath, contents: interactionJson).ConfigureAwait(continueOnCapturedContext: false);
        }

        if (!string.IsNullOrWhiteSpace(options.Qf01OutputPath))
        {
            await WriteEvidenceAsync(path: options.Qf01OutputPath, contents: qf01Json).ConfigureAwait(continueOnCapturedContext: false);
        }

        int result = InteractionEvidence.Validate(System.Text.Encoding.UTF8.GetBytes(interactionJson),
            options.FixtureDigest!, options.PayloadDigest!, options.HostDigest!, TextWriter.Null);
        Console.WriteLine($"INTERACTIVE_MEASUREMENT_COMPLETE result={result} qf01Passed={qf01Passed}");
        return result != 0 ? result : options.IncludeExtended && !qf01Passed ? 2 : 0;
    }

    private static bool TryParseArguments(string[] args, out CliOptions? options, out string? error)
    {
        options = null;
        error = null;

        bool measureInteractive = false;
        Uri? baseUrl = null;
        string[] engines = [.. QualificationContract.DefaultEngines];
        int minimumChecks = QualificationContract.RequiredCheckIds.Count;
        string? outputPath = null;
        string? receiptOutputPath = null;
        string? sourceDigest = null;
        string? buildDigest = null;
        string? payloadDigest = null;
        string? fixtureDigest = null;
        string? hostDigest = null;
        string? commit = null;
        string? dirtyDigest = null;
        bool dirtySpecified = false;
        string testRunnerRid = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        string? fixturesDirectory = null;
        string? interactionOutputPath = null;
        string? qf01OutputPath = null;
        bool? includeExtended = null;

        for (int index = 0; index < args.Length; index++)
        {
            string arg = args[index];
            string? NextValue() => index + 1 < args.Length ? args[++index] : null;

            switch (arg)
            {
                case "--measure-interactive":
                    measureInteractive = true;
                    break;
                case "--base-url":
                    if (NextValue() is not { } rawUrl || !Uri.TryCreate(rawUrl, UriKind.Absolute, out baseUrl)
                        || baseUrl.Scheme is not ("http" or "https") || baseUrl.UserInfo.Length != 0
                        || baseUrl.PathAndQuery != "/" || baseUrl.Fragment.Length != 0)
                    {
                        error = "--base-url requires an HTTP or HTTPS origin without credentials.";
                        return false;
                    }
                    break;
                case "--engines":
                    if (NextValue() is not { } rawEngines || string.IsNullOrWhiteSpace(rawEngines))
                    {
                        error = "--engines requires a comma-separated list of engines.";
                        return false;
                    }
                    engines = rawEngines
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(CultureInfo.InvariantCulture.TextInfo.ToLower)
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();
                    break;
                case "--minimum-expected-checks":
                    if (NextValue() is not { } rawMin
                        || !int.TryParse(rawMin, NumberStyles.Integer, CultureInfo.InvariantCulture, out minimumChecks)
                        || minimumChecks < 1)
                    {
                        error = "--minimum-expected-checks requires a positive integer.";
                        return false;
                    }
                    break;
                case "--output":
                    outputPath = NextValue();
                    break;
                case "--receipt-output":
                    receiptOutputPath = NextValue();
                    break;
                case "--source-digest":
                    sourceDigest = NextValue();
                    break;
                case "--build-digest":
                    buildDigest = NextValue();
                    break;
                case "--payload-digest":
                    payloadDigest = NextValue();
                    break;
                case "--fixture-digest":
                    fixtureDigest = NextValue();
                    break;
                case "--host-digest":
                    hostDigest = NextValue();
                    break;
                case "--commit":
                    commit = NextValue();
                    break;
                case "--dirty-digest":
                    string? rawDirty = NextValue();
                    dirtySpecified = rawDirty is not null;
                    dirtyDigest = string.Equals(a: rawDirty, b: "null", StringComparison.OrdinalIgnoreCase) ? null : rawDirty;
                    break;
                case "--test-runner-rid":
                    testRunnerRid = NextValue() ?? string.Empty;
                    break;
                case "--fixtures-dir":
                    fixturesDirectory = NextValue();
                    break;
                case "--interaction-output":
                    interactionOutputPath = NextValue();
                    break;
                case "--qf01-output":
                    qf01OutputPath = NextValue();
                    break;
                case "--include-extended":
                    if (NextValue() is not { } rawExt || !bool.TryParse(rawExt, out bool requestedExtended))
                    {
                        error = "--include-extended requires true or false.";
                        return false;
                    }
                    includeExtended = requestedExtended;
                    break;
                default:
                    error = "Unknown argument.";
                    return false;
            }
        }

        if (baseUrl is null)
        {
            error = "--base-url is required.";
            return false;
        }

        if (engines.Length == 0 || engines.Any(engine => !QualificationContract.DefaultEngines.Contains(engine)))
        {
            error = "Unsupported engine selection.";
            return false;
        }

        if (measureInteractive)
        {
            if (!InteractionEvidence.IsDigest(fixtureDigest ?? string.Empty)
                || !InteractionEvidence.IsDigest(payloadDigest ?? string.Empty)
                || !InteractionEvidence.IsDigest(hostDigest ?? string.Empty)
                || (includeExtended ?? fixturesDirectory is not null) && !Directory.Exists(fixturesDirectory))
            {
                error = "Supply valid fixture, payload and host digests and --fixtures-dir for extended measurements.";
                return false;
            }
        }
        else if (!string.IsNullOrWhiteSpace(receiptOutputPath))
        {
            if (!InteractionEvidence.IsDigest(sourceDigest ?? string.Empty)
                || !InteractionEvidence.IsDigest(buildDigest ?? string.Empty)
                || !InteractionEvidence.IsDigest(payloadDigest ?? string.Empty)
                || !QualificationReceiptWriter.IsHex(commit ?? string.Empty, 40)
                || !InteractionEvidence.IsDigest(hostDigest ?? string.Empty)
                || !dirtySpecified || dirtyDigest is not null && !InteractionEvidence.IsDigest(dirtyDigest)
                || testRunnerRid != System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier)
            {
                error = "Supply source, build, payload, commit, dirty-input and host identities with the actual runner RID.";
                return false;
            }
        }

        options = new CliOptions
        {
            MeasureInteractive = measureInteractive,
            BaseUrl = baseUrl,
            Engines = engines,
            MinimumExpectedChecks = minimumChecks,
            OutputPath = outputPath,
            ReceiptOutputPath = receiptOutputPath,
            SourceDigest = sourceDigest,
            BuildDigest = buildDigest,
            PayloadDigest = payloadDigest,
            FixtureDigest = fixtureDigest,
            HostDigest = hostDigest,
            Commit = commit,
            DirtyDigest = dirtyDigest,
            TestRunnerRid = testRunnerRid,
            FixturesDirectory = fixturesDirectory,
            InteractionOutputPath = interactionOutputPath,
            Qf01OutputPath = qf01OutputPath,
            IncludeExtended = includeExtended ?? fixturesDirectory is not null
        };
        return true;
    }

    private static async Task WriteEvidenceAsync(string path, string contents)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await output.WriteAsync(System.Text.Encoding.UTF8.GetBytes(contents)).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static Task PrintUsageAsync() =>
        Console.Error.WriteLineAsync(
            "Usage: Configurator.BrowserQualification --self-test"
            + " | --standalone-env-schema --base-url http://127.0.0.1:PORT"
            + " | --base-url URL [--engines chromium,firefox,webkit] [--minimum-expected-checks 16] [--output FILE] [--receipt-output FILE --source-digest SHA256 --build-digest SHA256 --payload-digest SHA256 --commit SHA1 --host-digest SHA256 --dirty-digest SHA256|null [--test-runner-rid RID]]"
            + " | --measure-interactive --base-url URL --fixture-digest SHA256 --payload-digest SHA256 --host-digest SHA256 [--fixtures-dir DIR] [--include-extended true|false] [--interaction-output FILE] [--qf01-output FILE]");

    private sealed record CliOptions
    {
        internal required bool MeasureInteractive { get; init; }
        internal required Uri? BaseUrl { get; init; }
        internal required IReadOnlyList<string> Engines { get; init; }
        internal required int MinimumExpectedChecks { get; init; }
        internal required string? OutputPath { get; init; }
        internal required string? ReceiptOutputPath { get; init; }
        internal required string? SourceDigest { get; init; }
        internal required string? BuildDigest { get; init; }
        internal required string? PayloadDigest { get; init; }
        internal required string? FixtureDigest { get; init; }
        internal required string? HostDigest { get; init; }
        internal required string? Commit { get; init; }
        internal required string? DirtyDigest { get; init; }
        internal required string TestRunnerRid { get; init; }
        internal required string? FixturesDirectory { get; init; }
        internal required string? InteractionOutputPath { get; init; }
        internal required string? Qf01OutputPath { get; init; }
        internal required bool IncludeExtended { get; init; }
    }
}
