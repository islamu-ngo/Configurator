namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

/// <summary>Profile authority is minted from the selected release, not from preparation metadata.</summary>
public sealed class DefinitionProfileActions
{
    private readonly DefinitionFormModel _form;
    public DefinitionProfileActions(Definition target, DefinitionFormModel form)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(form);
        if (!ReferenceEquals(objA: target.Preparation, objB: form.Definition)) throw new ArgumentException(message: "profile-target-mismatch", paramName: nameof(target));
        Target = target;
        _form = form;
    }
    public Definition Target { get; }
    public Task<bool> OpenAsync(Func<CancellationToken, Task<UnlockedProfile>> unlock, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(unlock);
        return _form.OpenProfileAsync(async token =>
        {
            UnlockedProfile profile = await unlock(token).ConfigureAwait(continueOnCapturedContext: false);
            try { return new ProfileWorkspaceSession(profile, Target); }
            catch
            {
                // Containment reason: Dispose the unlocked profile if workspace construction fails before ownership transfers.
                profile.Dispose(); throw;
            }
        }, cancellationToken);
    }
    public bool AdoptBrowserProfile(long expectedRevision, Guid reference, ProfileProtectionMode mode,
        JsonElement publicValues, IReadOnlyList<DefinitionPath> retainedPaths, Action retire, Action discardOutput)
    {
        ArgumentNullException.ThrowIfNull(retainedPaths);
        return _form.AdoptBrowserProfile(expectedRevision, reference, mode, publicValues, retainedPaths, retire: retire, discardOutput: discardOutput);
    }
}
