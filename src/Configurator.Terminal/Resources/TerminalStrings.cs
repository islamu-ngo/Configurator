namespace Configurator.Terminal.Resources;

using System.Globalization;
using System.Resources;
using System.Text.Json;
using Configurator.Artifacts;
using Configurator.Presentation;
using Configurator.Terminal.Operations;

internal static class TerminalStrings
{
    private static readonly ResourceManager Resources = new(typeof(TerminalStrings));
    internal static string Get(string key, string locale = "en") => Resources.GetString(key, Culture(locale)) ?? key;

    internal static CultureInfo Culture(string locale)
    {
        try { return CultureInfo.GetCultureInfo(locale); }
        catch (CultureNotFoundException) { return CultureInfo.GetCultureInfo("en"); }
    }

    internal static string FormatHelp(DefinitionEditorPresentation? presentation, JsonElement metadata, string locale = "en")
    {
        string Get(string key) => TerminalStrings.Get(key: key, locale: locale);
        if (presentation is null) return string.Empty;
        var parts = new List<string>();
        if (presentation.Description is { Length: > 0 } description) parts.Add(description);
        if (presentation.Instructions is { Length: > 0 } instructions) parts.Add(instructions);
        var qualifiers = new List<string>();
        if (presentation.Units is { Length: > 0 } units) qualifiers.Add(Get("UnitsLabel") + ": " + units);
        if (presentation.IfOmittedDisplay is { Length: > 0 } ifOmitted) qualifiers.Add(ifOmitted);
        if (qualifiers.Count > 0) parts.Add(string.Join(" | ", qualifiers));
        if (presentation.IsDeprecated)
        {
            string badge = presentation.DeprecationGuidance is { Length: > 0 } guide
                ? Get("DeprecatedBadge") + ": " + guide
                : Get("DeprecatedBadge");
            parts.Add(badge);
        }
        if (CredentialHelpKey(metadata) is { } credentialKey) parts.Add(Get(credentialKey));
        parts.AddRange(presentation.Choices.Where(HasChoiceHelp)
            .Select(choice => FormatChoiceHelp(choice, locale)));
        parts.AddRange(presentation.Links.Select(link => link.Title + ": " + link.Url.OriginalString));
        return string.Join("\n", parts);
    }

    private static string? CredentialHelpKey(JsonElement metadata)
    {
        if (!metadata.TryGetProperty("x-configurator", out JsonElement extension) ||
            !extension.TryGetProperty("secret", out JsonElement secret)) return null;
        return secret.GetProperty("acquisition").GetString() switch
        {
            "issuer" => "CredentialIssuer",
            "local" => "CredentialCreate",
            _ => "CredentialExisting"
        };
    }

    private static bool HasChoiceHelp(DefinitionChoicePresentation choice) =>
        choice.Explanation is { Length: > 0 } || choice.IsDeprecated;

    private static string FormatChoiceHelp(DefinitionChoicePresentation choice, string locale) =>
        choice.Label
        + (choice.HasCopyableWireToken && choice.WireToken != choice.Label ? $" ({choice.WireToken})" : "")
        + (choice.IsDeprecated && choice.DeprecationGuidance is { Length: > 0 } dep
            ? $" [{Get(key: "DeprecatedBadge", locale: locale)}: {dep}]" : "")
        + (choice.Explanation is { Length: > 0 } exp ? ": " + exp : "");

    /// <summary>Wraps inert public guidance lines without interpreting markup, links or terminal escape sequences.</summary>
    internal static IReadOnlyList<string> WrapLines(string text, int width)
    {
        width = Math.Max(val1: 1, val2: width);
        var lines = new List<string>();
        foreach (string paragraph in text.Replace(oldValue: "\r\n", newValue: "\n", StringComparison.Ordinal).Split('\n'))
        {
            string safe = Safe(paragraph);
            if (safe.Length == 0) lines.Add("");
            for (int start = 0; start < safe.Length;)
            {
                int remaining = safe.Length - start;
                if (remaining <= width)
                {
                    lines.Add(safe[start..]);
                    break;
                }
                int length = width;
                int breakAt = safe.LastIndexOf(' ', startIndex: start + width - 1, count: width);
                if (breakAt > start) length = breakAt - start;
                else if (char.IsHighSurrogate(safe[start + length - 1])) length--;
                if (length <= 0) length = Math.Min(val1: 2, val2: remaining);
                lines.Add(safe.Substring(startIndex: start, length: length));
                start += length;
                while (start < safe.Length && safe[start] == ' ') start++;
            }
        }
        return lines;
    }

    private static string PublicationStateKey(ProtectedArtifactPublicationReceipt receipt, bool succeeded, int installed)
    {
        if (receipt.Failed) return "PublicationFailed";
        if (receipt.IsUnknown) return "PublicationUnknown";
        if (!receipt.IsSettled) return "PublicationInProgress";
        if (succeeded) return "ProtectedDraftSaved";
        return installed > 0 ? "PartialBundle" : "ProtectedDraftFailed";
    }

    internal static string FormatReceipt(ProtectedArtifactPublicationReceipt receipt, int index, string locale = "en")
    {
        string Get(string key) => TerminalStrings.Get(key: key, locale: locale);
        bool succeeded = TerminalPublicationSettlement.Succeeded(receipt);
        int installed = receipt.Outcomes.Count(item => item.Result is { InstallationEstablished: true });
        string state = Get(PublicationStateKey(receipt, succeeded, installed));
        if (receipt.Outcomes.Count > 0)
        {
            index = Math.Clamp(value: index, min: 0, max: receipt.Outcomes.Count - 1);
            state += string.Create(Culture(locale), $" {installed}/{receipt.Outcomes.Count}. {index + 1}/{receipt.Outcomes.Count} ") + FormatOutcome(receipt, index, locale);
        }
        return $"{Get("PublicationAttempt")} {receipt.AttemptId:N}: {state}"
            + (installed > 0 && !succeeded ? " " + Get("ManualRecovery") : string.Empty)
            + (receipt.CleanupFailed ? " " + Get("PublicationCleanupFailed") : string.Empty)
            + (receipt.CompletionCode is { } code && code != ProtectedArtifactBundleCompletionCode.Completed ? " " + Get("Completion" + code) : string.Empty);
    }

    internal static string FormatClosingReceipt(ProtectedArtifactPublicationReceipt receipt, string locale = "en")
    {
        string Get(string key) => TerminalStrings.Get(key: key, locale: locale);
        string state = receipt.IsUnknown || !receipt.IsSettled ? Get("PublicationUnknown")
            : receipt.Failed ? Get("PublicationFailed") : receipt.CompletionCode is { } code ? Get("Completion" + code) : string.Empty;
        return $"{Get("PublicationAttempt")} {receipt.AttemptId:N}: {state}. "
            + string.Join("; ", Enumerable.Range(start: 0, count: receipt.Outcomes.Count).Select(index => FormatOutcome(receipt, index, locale)))
            + (receipt.CleanupFailed ? " " + Get("PublicationCleanupFailed") : string.Empty);
    }

    private static string FormatOutcome(ProtectedArtifactPublicationReceipt receipt, int index, string locale)
    {
        string Get(string key) => TerminalStrings.Get(key: key, locale: locale);
        ProtectedArtifactBundleOutcome outcome = receipt.Outcomes[index];
        if (outcome.Result is not { } result)
        {
            bool unknown = !receipt.IsSettled || outcome.IsUnknown ||
                (receipt.IsUnknown && !receipt.Outcomes.Any(item => item.IsUnknown));
            return Safe(outcome.ArtifactId) + ": " + Get(unknown ? "PublicationUnknown" : "NotAttempted");
        }
        return Safe(outcome.ArtifactId) + ": " + Get("Output" + result.Status)
            + (result.InstallationEstablished ? " [" + Get("InstallationEstablished") + "; "
                + Get(result.VerificationSucceeded ? "VerificationSucceeded" : "VerificationFailed")
                + "; " + Get("CurrentIntegrityNotGuaranteed") + "]" : string.Empty)
            + (result.CleanupFailed ? " " + Get("PublicationCleanupFailed") : string.Empty);
    }

    private static string Safe(string text) => new(text.Select(character => char.IsControl(character) ? ' ' : character).ToArray());
}
