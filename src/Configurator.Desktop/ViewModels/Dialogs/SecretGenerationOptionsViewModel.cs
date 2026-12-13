namespace Configurator.Desktop.ViewModels.Dialogs;

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Configurator.Core.Secrets;
using Configurator.Desktop.Resources;
using Configurator.Presentation;

/// <summary>Validates option edits against the active session before a new preview is generated.</summary>
internal abstract class SecretGenerationOptionsViewModel : ObservableObject
{
    private string _lengthText;
    private bool _includeLowercase;
    private bool _includeUppercase;
    private bool _includeDigits;
    private bool _includeSymbols;
    private string _additionalForbiddenCharacters = string.Empty;

    protected SecretGenerationOptionsViewModel(DefinitionFormModel form, DefinitionSecretGeneratorSession session, DesktopStrings strings)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(strings);

        Session = session;
        Strings = strings;
        Bounds = session.Bounds;
        _lengthText = (Bounds.IsPasswordBased
            ? session.Options.Length ?? Bounds.DefaultLength
            : session.Options.Bytes ?? Bounds.DefaultBytes)
            .ToString(CultureInfo.InvariantCulture);
        _includeLowercase = session.Options.IncludeLowercase ?? false;
        _includeUppercase = session.Options.IncludeUppercase ?? false;
        _includeDigits = session.Options.IncludeDigits ?? false;
        _includeSymbols = session.Options.IncludeSymbols ?? false;
        _additionalForbiddenCharacters = session.Options.AdditionalForbiddenCharacters;
    }

    public DefinitionSecretGeneratorSession Session { get; }
    public SecretGenerationBounds Bounds { get; }
    public DesktopStrings Strings { get; }
    public bool IsPasswordBased => Bounds.IsPasswordBased;
    public bool IsByteTokenBased => Bounds.IsByteTokenBased;
    public bool ShowsByteLengthInput => Bounds.IsByteTokenBased && Bounds.MaxBytes > Bounds.MinBytes;
    public bool ShowLowercaseOption => Bounds.AllowsLowercaseToggle || Bounds.RequireLowercase;
    public bool ShowUppercaseOption => Bounds.AllowsUppercaseToggle || Bounds.RequireUppercase;
    public bool ShowDigitsOption => Bounds.AllowsDigitsToggle || Bounds.RequireDigits;
    public bool ShowSymbolsOption => Bounds.AllowsSymbolsToggle || Bounds.RequireSymbols;

    public string LengthFieldLabel => Bounds.IsPasswordBased
        ? $"{Strings["SecretLengthLabel"]} ({Bounds.MinLength}–{Bounds.MaxLength})"
        : $"{Strings["SecretByteLengthLabel"]} ({Bounds.MinBytes}–{Bounds.MaxBytes})";

    public string LengthText
    {
        get => _lengthText;
        set
        {
            if (IsDisposed || !SetProperty(ref _lengthText, value)) return;
            ClearPreviewState();
            int parsed = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numeric)
                ? numeric
                : 0;
            Session.UpdateOptions(Bounds.IsPasswordBased
                ? Session.Options with { Length = parsed }
                : Session.Options with { Bytes = parsed });
            NotifySessionDerivedState();
        }
    }

    public bool IncludeLowercase
    {
        get => _includeLowercase;
        set
        {
            if (IsDisposed || !Bounds.AllowsLowercaseToggle || !SetProperty(ref _includeLowercase, value)) return;
            ApplyOptionsUpdate(Session.Options with { IncludeLowercase = value });
        }
    }

    public bool IncludeUppercase
    {
        get => _includeUppercase;
        set
        {
            if (IsDisposed || !Bounds.AllowsUppercaseToggle || !SetProperty(ref _includeUppercase, value)) return;
            ApplyOptionsUpdate(Session.Options with { IncludeUppercase = value });
        }
    }

    public bool IncludeDigits
    {
        get => _includeDigits;
        set
        {
            if (IsDisposed || !Bounds.AllowsDigitsToggle || !SetProperty(ref _includeDigits, value)) return;
            ApplyOptionsUpdate(Session.Options with { IncludeDigits = value });
        }
    }

    public bool IncludeSymbols
    {
        get => _includeSymbols;
        set
        {
            if (IsDisposed || !Bounds.AllowsSymbolsToggle || !SetProperty(ref _includeSymbols, value)) return;
            ApplyOptionsUpdate(Session.Options with { IncludeSymbols = value });
        }
    }

    public string AdditionalForbiddenCharacters
    {
        get => _additionalForbiddenCharacters;
        set
        {
            string normalized = value ?? string.Empty;
            if (IsDisposed || !Bounds.IsPasswordBased || !SetProperty(ref _additionalForbiddenCharacters, normalized)) return;
            ApplyOptionsUpdate(Session.Options with { AdditionalForbiddenCharacters = normalized });
        }
    }

    private void ApplyOptionsUpdate(SecretGenerationOptions updated)
    {
        ClearPreviewState();
        Session.UpdateOptions(updated);
        NotifySessionDerivedState();
    }

    protected bool IsDisposed { get; set; }
    protected abstract void ClearPreviewState();
    protected abstract void NotifySessionDerivedState();
}
