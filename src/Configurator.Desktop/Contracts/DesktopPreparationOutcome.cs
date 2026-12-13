namespace Configurator.Desktop.Contracts;

/// <summary>Distinguishes invalid input from cancellation, retired work, and an implementation fault.</summary>
internal enum DesktopPreparationOutcome
{
    Prepared,
    Invalid,
    Cancelled,
    Retired,
    Faulted,
    Busy
}
