namespace Configurator.Browser.Coordination;

using Configurator.Browser.Profiles;
using Configurator.Presentation;

/// <summary>The editor advances this authority without giving suspended operations a reference to the view.</summary>
internal sealed class BrowserWorkspaceAuthority
{
    internal Guid WorkspaceId { get; } = Guid.NewGuid();
    internal long Generation { get; set; }
    internal long ConsentEpoch { get; set; } = 1;
    internal bool Ready { get; set; }

    internal ProfileWorkerAuthority Capture(DefinitionFormModel form) => new()
    {
        WorkspaceId = WorkspaceId,
        Generation = Generation,
        AnswerRevision = form.InputRevision,
        ConsentEpoch = ConsentEpoch,
        ConsentGranted = Ready && form.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled
    };
}
