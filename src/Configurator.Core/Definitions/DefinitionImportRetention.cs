namespace Configurator.Core.Definitions;

using System.Text.Json;

internal static class DefinitionImportRetention
{
    internal static bool RetainsMembers(JsonElement supplied, JsonElement effective, DefinitionImportWork work)
    {
        using var steps = CompareMembers(supplied: supplied, effective: effective);
        while (steps.MoveNext())
        {
            if (!steps.Current) return false;
            work.Visit();
        }
        return true;
    }

    internal static async ValueTask<bool> RetainsMembersAsync(JsonElement supplied, JsonElement effective, DefinitionImportWork work)
    {
        using var steps = CompareMembers(supplied: supplied, effective: effective);
        while (steps.MoveNext())
        {
            if (!steps.Current) return false;
            await work.VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        return true;
    }

    // Charge before examining each pair; a mismatch ends comparison without charging later siblings.
    private static IEnumerator<bool> CompareMembers(JsonElement supplied, JsonElement effective)
    {
        yield return true;
        if (supplied.ValueKind == JsonValueKind.Object)
        {
            using var members = CompareObject(supplied: supplied, effective: effective);
            while (members.MoveNext()) yield return members.Current;
            yield break;
        }
        if (supplied.ValueKind == JsonValueKind.Array)
        {
            if (effective.ValueKind != JsonValueKind.Array || supplied.GetArrayLength() != effective.GetArrayLength())
            {
                yield return false;
                yield break;
            }
            foreach (var pair in supplied.EnumerateArray().Zip(effective.EnumerateArray()))
            {
                using var steps = CompareMembers(supplied: pair.First, effective: pair.Second);
                while (steps.MoveNext()) yield return steps.Current;
            }
            yield break;
        }
        if (!JsonElement.DeepEquals(element1: supplied, element2: effective)) yield return false;
    }

    private static IEnumerator<bool> CompareObject(JsonElement supplied, JsonElement effective)
    {
        if (effective.ValueKind != JsonValueKind.Object)
        {
            yield return false;
            yield break;
        }
        foreach (JsonProperty member in supplied.EnumerateObject())
        {
            if (!effective.TryGetProperty(member.Name, out JsonElement child))
            {
                yield return false;
                yield break;
            }
            using var steps = CompareMembers(supplied: member.Value, effective: child);
            while (steps.MoveNext()) yield return steps.Current;
        }
    }
}
