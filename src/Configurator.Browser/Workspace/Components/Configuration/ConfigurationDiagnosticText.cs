namespace Configurator.Browser.Components.Configuration;

using Configurator.Presentation;

internal static class ConfigurationDiagnosticText
{
    internal static string Describe(string code, string locale) => $"{PresentationStrings.Diagnostic(code: code, locale: locale)} ({code})";

    internal static string ConstraintGuidance(DefinitionConstraintNotice notice) =>
        string.IsNullOrWhiteSpace(notice.Message) ? notice.Title : notice.Message;
}
