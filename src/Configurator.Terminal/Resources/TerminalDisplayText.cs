namespace Configurator.Terminal.Resources;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation;

internal static class TerminalDisplayText
{
    internal static string SingleLine(string text) =>
        new(text.Select(character => char.IsControl(character) ? ' ' : character).ToArray());

    internal static string Status(string key, string locale, IReadOnlyList<DefinitionDiagnostic> diagnostics)
    {
        string title = TerminalStrings.Get(key: key, locale: locale);
        if (diagnostics.Count == 0) return title;
        return title + " " + string.Join(", ", diagnostics.Select(diagnostic =>
            PresentationStrings.Diagnostic(code: diagnostic.Code, locale: locale) + " " +
            JsonSerializer.Serialize(new[] { diagnostic.FieldId }.Concat(diagnostic.RelativePath))));
    }
}
