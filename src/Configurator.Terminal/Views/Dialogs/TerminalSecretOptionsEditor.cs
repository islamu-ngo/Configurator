namespace Configurator.Terminal.Views.Dialogs;

using System.Globalization;
using Configurator.Core.Secrets;
using Configurator.Presentation;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.Drawing;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Projects the admitted generation bounds and edits options without handling candidate bytes.</summary>
internal sealed class TerminalSecretOptionsEditor
{
    private readonly DefinitionFormModel _form;
    private readonly DefinitionSecretGeneratorSession _session;
    private readonly Action<SecretGenerationOptions> _applyOptions;
    private Label BoundsLabel { get; }
    private TextField LengthOrBytesField { get; }
    private TextField ForbiddenField { get; }
    private Button LowerButton { get; }
    private Button UpperButton { get; }
    private Button DigitsButton { get; }
    private Button SymbolsButton { get; }
    private Label ComplianceLabel { get; }
    private bool _syncingControls;

    internal TerminalSecretOptionsEditor(View parent, DefinitionFormModel form,
        DefinitionSecretGeneratorSession session, Action<SecretGenerationOptions> applyOptions)
    {
        _form = form;
        _session = session;
        _applyOptions = applyOptions;
        BoundsLabel = parent.AddChild(new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 });

        SecretGenerationBounds bounds = _session.Bounds;
        bool passwordBased = bounds.IsPasswordBased;
        LengthOrBytesField = AddSizeField(parent, bounds);
        ForbiddenField = AddForbiddenField(parent, bounds);
        LowerButton = parent.AddChild(CreateToggle(0, static options => options with { IncludeLowercase = !(options.IncludeLowercase ?? true) }));
        UpperButton = parent.AddChild(CreateToggle(17, static options => options with { IncludeUppercase = !(options.IncludeUppercase ?? true) }));
        DigitsButton = parent.AddChild(CreateToggle(34, static options => options with { IncludeDigits = !(options.IncludeDigits ?? true) }));
        SymbolsButton = parent.AddChild(CreateToggle(51, static options => options with { IncludeSymbols = !(options.IncludeSymbols ?? true) }));
        LowerButton.Visible = passwordBased && bounds.AllowsLowercaseToggle;
        UpperButton.Visible = passwordBased && bounds.AllowsUppercaseToggle;
        DigitsButton.Visible = passwordBased && bounds.AllowsDigitsToggle;
        SymbolsButton.Visible = passwordBased && bounds.AllowsSymbolsToggle;

        ComplianceLabel = parent.AddChild(new Label { X = 0, Y = 3, Width = Dim.Fill(), Height = 2 });
    }

    private TextField AddSizeField(View parent, SecretGenerationBounds bounds)
    {
        string sizeKey = bounds.IsPasswordBased ? "SecretLengthLabel" : "SecretBytesLabel";
        parent.AddCaption(0, 1, 10, TerminalStrings.Get(key: sizeKey, locale: _form.Locale), bounds.SupportsOptions);
        return parent.AddChild(new TextField
        {
            X = 11,
            Y = 1,
            Width = 8,
            Height = 1,
            Visible = bounds.SupportsOptions,
            Enabled = bounds.SupportsOptions
        });
    }

    private TextField AddForbiddenField(View parent, SecretGenerationBounds bounds)
    {
        parent.AddCaption(21, 1, 10, TerminalStrings.Get(key: "SecretForbiddenLabel", locale: _form.Locale),
            bounds.IsPasswordBased && bounds.SupportsOptions);
        return parent.AddChild(new TextField
        {
            X = 32,
            Y = 1,
            Width = Dim.Fill(),
            Height = 1,
            Visible = bounds.IsPasswordBased && bounds.SupportsOptions,
            Enabled = bounds.IsPasswordBased && bounds.SupportsOptions
        });
    }

    internal void Bind(Label status)
    {
        LengthOrBytesField.ValueChanged += (_, _) => OnNumericOrForbiddenChanged(status);
        ForbiddenField.ValueChanged += (_, _) => OnNumericOrForbiddenChanged(status);
    }

    private Button CreateToggle(int x, Func<SecretGenerationOptions, SecretGenerationOptions> toggle)
    {
        var button = new Button
        {
            X = x,
            Y = 2,
            Width = 16,
            Height = 1,
            BorderStyle = LineStyle.None,
            ShadowStyle = null
        };
        button.Accepting += (_, args) =>
        {
            args.Handled = true;
            _applyOptions(toggle(_session.Options));
        };
        return button;
    }

    private void OnNumericOrForbiddenChanged(Label status)
    {
        if (_syncingControls || !_session.Bounds.SupportsOptions) return;
        SecretGenerationOptions current = _session.Options;
        if (_session.Bounds.IsPasswordBased)
        {
            if (!int.TryParse(LengthOrBytesField.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int len))
            {
                status.Text = TerminalStrings.Get(key: "SecretInvalidBounds", locale: _form.Locale);
                return;
            }
            _applyOptions(current with { Length = len, AdditionalForbiddenCharacters = ForbiddenField.Text });
        }
        else if (_session.Bounds.IsByteTokenBased)
        {
            if (!int.TryParse(LengthOrBytesField.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bytes))
            {
                status.Text = TerminalStrings.Get(key: "SecretInvalidBounds", locale: _form.Locale);
                return;
            }
            _applyOptions(current with { Bytes = bytes });
        }
    }

    internal void Refresh()
    {
        _syncingControls = true;
        try
        {
            SecretGenerationBounds bounds = _session.Bounds;
            SecretGenerationOptions opts = _session.Options;
            CultureInfo culture = TerminalStrings.Culture(_form.Locale);

            if (bounds.IsPasswordBased)
            {
                RefreshPassword(bounds, opts, culture);
            }
            else if (bounds.IsByteTokenBased)
            {
                BoundsLabel.Text = TerminalDisplayText.SingleLine(string.Format(culture, "{0} [{1}..{2}]",
                    arg0: bounds.Kind.ToString(), arg1: bounds.MinBytes, arg2: bounds.MaxBytes));
                string sizeText = (opts.Bytes ?? bounds.DefaultBytes).ToString(CultureInfo.InvariantCulture);
                if (LengthOrBytesField.Text != sizeText) LengthOrBytesField.Text = sizeText;
            }
            else
            {
                BoundsLabel.Text = TerminalDisplayText.SingleLine(bounds.Kind.ToString());
            }

            string policyText = _session.MeetsPolicy
                ? TerminalStrings.Get(key: "SecretEntropyReady", locale: _form.Locale)
                : !_session.MeetsEntropyFloor
                    ? TerminalStrings.Get(key: "SecretEntropyLow", locale: _form.Locale)
                    : TerminalStrings.Get(key: "SecretInvalidBounds", locale: _form.Locale);
            ComplianceLabel.Text = TerminalDisplayText.SingleLine(string.Format(culture, "{0:F1} bits | {1}", arg0: _session.EstimatedEntropyBits, arg1: policyText));
        }
        finally
        {
            _syncingControls = false;
        }
    }

    private void RefreshPassword(SecretGenerationBounds bounds, SecretGenerationOptions opts, CultureInfo culture)
    {
        BoundsLabel.Text = TerminalDisplayText.SingleLine(string.Format(culture, "{0} [{1}..{2}]",
            arg0: bounds.Kind.ToString(), arg1: bounds.MinLength, arg2: bounds.MaxLength));
        string sizeText = (opts.Length ?? bounds.DefaultLength).ToString(CultureInfo.InvariantCulture);
        if (LengthOrBytesField.Text != sizeText) LengthOrBytesField.Text = sizeText;
        if (ForbiddenField.Text != opts.AdditionalForbiddenCharacters) ForbiddenField.Text = opts.AdditionalForbiddenCharacters;
        LowerButton.Text = ToggleText(opts.IncludeLowercase ?? true, "SecretLowerLabel");
        UpperButton.Text = ToggleText(opts.IncludeUppercase ?? true, "SecretUpperLabel");
        DigitsButton.Text = ToggleText(opts.IncludeDigits ?? true, "SecretDigitsLabel");
        SymbolsButton.Text = ToggleText(opts.IncludeSymbols ?? true, "SecretSymbolsLabel");
    }

    private string ToggleText(bool enabled, string key) =>
        TerminalDisplayText.SingleLine((enabled ? "[x] " : "[ ] ") + TerminalStrings.Get(key: key, locale: _form.Locale));

}
