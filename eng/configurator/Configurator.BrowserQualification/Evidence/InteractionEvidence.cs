using System.Text.Json;

namespace Configurator.BrowserQualification;

/// <summary>Validates measured records without launching browsers or granting support.</summary>
internal static class InteractionEvidence
{
    internal const int MaximumBytes = 16 * 1024 * 1024;
    internal static readonly string[] Journeys =
    [
        "fresh-environment", "switch-manifest", "ten-scalars", "ten-short-choices",
        "obscure-correction", "import-compare", "deferred-draft",
        "bulk-edit-malformed-recovery", "consent-revoke-editor"
    ];
    private static readonly string[] ExtendedScaleJourneys =
    [
        "few-root-deep-tree", "wide-nested-object", "large-map-list",
        "multi-artifact", "many-active-corrections",
        "compact-101", "compact-600",
        "compact-section-jump", "compact-edit-during-admission",
        "compact-search-filter", "compact-provider-reveal",
        "compact-group-toggle", "compact-inline-panel"
    ];

    internal static bool IsDigest(string value) =>
        value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static int Validate(byte[] bytes, string fixture, string payload, string host, TextWriter output)
    {
        try
        {
            Require(bytes.Length is > 0 and <= MaximumBytes);
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            JsonElement root = document.RootElement;
            Fields(root, "format", "synthetic", "fixture", "payload", "host", "status", "cohorts");
            Require(root.GetProperty("format").GetString() == "synthetic-interaction-0.0.1"
                && root.GetProperty("synthetic").GetBoolean()
                && root.GetProperty("status").GetString() == "complete"
                && root.GetProperty("fixture").GetString() == fixture
                && root.GetProperty("payload").GetString() == payload
                && root.GetProperty("host").GetString() == host);
            JsonElement cohorts = root.GetProperty("cohorts");
            Require(cohorts.ValueKind == JsonValueKind.Array && cohorts.GetArrayLength() is >= 36 and <= 160);
            var keys = new HashSet<(string Journey, string Direction, int Rate)>();
            var reports = new List<object>();
            bool passed = true;
            foreach (JsonElement cohort in cohorts.EnumerateArray())
            {
                Fields(cohort, "journey", "direction", "rate", "status", "warmups", "contentBudgetMs", "samples");
                string journey = cohort.GetProperty("journey").GetString()!;
                string direction = cohort.GetProperty("direction").GetString()!;
                int rate = cohort.GetProperty("rate").GetInt32();
                Require((Journeys.Contains(journey) || ExtendedScaleJourneys.Contains(journey))
                    && direction is "forward" or "reverse" && rate is 1 or 4
                    && keys.Add((journey, direction, rate))
                    && cohort.GetProperty("status").GetString() == "complete"
                    && cohort.GetProperty("warmups").GetInt32() == 5);
                double contentBudget = Number(cohort, "contentBudgetMs");
                // Conservative inherited control/transition ceiling. A producer must
                // declare any tighter journey limit; the tool cannot infer scenario semantics.
                Require(contentBudget > 0 && contentBudget <= 100 * rate);
                JsonElement samples = cohort.GetProperty("samples");
                Require(samples.ValueKind == JsonValueKind.Array && samples.GetArrayLength() == 46);
                var content = new List<double>();
                var feedback = new List<double>();
                var completion = new List<double>();
                var settlement = new List<double>();
                var tasks = new List<double>();
                var outliers = new List<int>();
                double previousSettlement = 0;
                bool cohortPassed = true;
                int ordinal = 0;
                foreach (JsonElement sample in samples.EnumerateArray())
                {
                    Fields(sample, "phase", "index", "trusted", "status", "startMs", "feedbackMs",
                        "contentMs", "completionMs", "settledMs", "maximumTaskMs");
                    Require(sample.GetProperty("phase").GetString() ==
                        (ordinal == 0 ? "first" : ordinal <= 5 ? "warmup" : "measured")
                        && sample.GetProperty("index").GetInt32() ==
                        (ordinal == 0 ? 1 : ordinal <= 5 ? ordinal : ordinal - 5)
                        && sample.GetProperty("trusted").GetBoolean()
                        && sample.GetProperty("status").GetString() == "complete");
                    double start = Number(sample, "startMs");
                    double acknowledgement = Number(sample, "feedbackMs");
                    double finalContent = Number(sample, "contentMs");
                    double completed = Number(sample, "completionMs");
                    double settled = Number(sample, "settledMs");
                    double task = Number(sample, "maximumTaskMs");
                    Require(previousSettlement <= start && start <= acknowledgement
                        && acknowledgement <= finalContent && finalContent <= completed && completed <= settled);
                    previousSettlement = settled;
                    bool feedbackOutlier = acknowledgement - start >= 50 * rate;
                    bool taskOutlier = ordinal > 0 && rate == 1 && task > 50;
                    if (feedbackOutlier || taskOutlier || finalContent - start >= contentBudget)
                        outliers.Add(ordinal);
                    // First-use and warmup feedback is retained and gated; only warmed
                    // task duration and measured content percentiles have those specific gates.
                    cohortPassed &= !feedbackOutlier && !taskOutlier;
                    if (ordinal >= 6)
                    {
                        content.Add(finalContent - start);
                        feedback.Add(acknowledgement - start);
                        completion.Add(completed - start);
                        settlement.Add(settled - start);
                        tasks.Add(task);
                    }
                    ordinal++;
                }
                cohortPassed &= Percentile(content, .95) < contentBudget;
                passed &= cohortPassed;
                reports.Add(new
                {
                    journey,
                    direction,
                    rate,
                    contentBudgetMs = contentBudget,
                    passed = cohortPassed,
                    content = Statistics(content),
                    feedback = Statistics(feedback),
                    completion = Statistics(completion),
                    settlement = Statistics(settlement),
                    maximumTask = Statistics(tasks),
                    outlierOrdinals = outliers,
                    // All first-use, warmup and measured records survive, even when a
                    // percentile passes with a slow tail. No winsorizing or trimming.
                    samples = samples.Clone()
                });
            }
            foreach (string journey in keys.Select(key => key.Journey).Concat(Journeys).Distinct())
                foreach (int rate in new[] { 1, 4 })
                    foreach (string direction in new[] { "forward", "reverse" })
                        Require(keys.Contains((journey, direction, rate)));
            output.WriteLine(JsonSerializer.Serialize(new
            {
                format = "synthetic-interaction-summary-0.0.1",
                synthetic = true,
                fixture,
                payload,
                host,
                passed,
                cohorts = reports,
                limitation = "Validates supplied synthetic records only; no producer authentication, browser execution, omitted-event detection or real cohort qualification."
            }));
            return passed ? 0 : 2;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException
            or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            output.WriteLine("MEASUREMENT_RECORDS_REJECTED");
            return 1;
        }
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException();
    }

    private static void Fields(JsonElement element, params string[] expected)
    {
        Require(element.ValueKind == JsonValueKind.Object);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
            Require(expected.Contains(property.Name, StringComparer.Ordinal) && seen.Add(property.Name));
        Require(seen.Count == expected.Length);
    }

    private static double Number(JsonElement element, string name)
    {
        double value = element.GetProperty(name).GetDouble();
        Require(double.IsFinite(value) && value >= 0 && value <= 1_000_000_000);
        return value;
    }

    private static double Percentile(List<double> values, double rank) =>
        values.Order().ElementAt((int)Math.Ceiling(values.Count * rank) - 1);

    private static object Statistics(List<double> values) => new
    {
        count = values.Count,
        p50Ms = Percentile(values, .5),
        p95Ms = Percentile(values, .95),
        maximumMs = values.Max()
    };

}
