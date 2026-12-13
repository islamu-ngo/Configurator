namespace Configurator.Browser.Interop.Workers;

using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Browser.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Microsoft.JSInterop;

/// <summary>Owns the copies passed to one worker request, including partially admitted credentials.</summary>
internal sealed class ProfileWorkerTransfer : IDisposable
{
    private byte[] _data = [], _password = [], _schema = [], _values = [];
    private readonly List<byte[]> _materials = [];

    internal void Admit(ProfileWorkerRequest command, ReadOnlyMemory<byte> payload, ReadOnlyMemory<byte> credential,
        IReadOnlyList<ReadOnlyMemory<byte>> recipients, IReadOnlyList<ReadOnlyMemory<byte>>? confirmations)
    {
        if (payload.Length > ProfileContainerPolicy.MaximumContainerBytes)
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        if (credential.Length > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes)
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        _data = payload.ToArray();
        _password = credential.ToArray();
        if (command.Operation is "unlock" or "recover")
        {
            int count = ProfileContainerPolicy.Admit(_data);
            if (command.RecipientIndex < 0 || command.RecipientIndex >= count)
                throw new ProfileException(ProfileFailureCode.InvalidContainer);
            ProfileContainerPolicy.ValidatePassphrase(_password, creating: false);
        }
        if (command.Operation is "seal" or "create")
            AdmitRecipients(recipients: recipients, confirmations: confirmations);
    }

    private void AdmitRecipients(IReadOnlyList<ReadOnlyMemory<byte>> recipients,
        IReadOnlyList<ReadOnlyMemory<byte>>? confirmations)
    {
        int count = recipients.Count;
        if (count is < 1 or > ProfileContainerPolicy.MaximumRecipients ||
            confirmations is null || confirmations.Count != count)
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        for (int index = 0; index < count; index++)
            AddRecipient(supplied: recipients[index], confirmation: confirmations[index]);
    }

    private void AddRecipient(ReadOnlyMemory<byte> supplied, ReadOnlyMemory<byte> confirmation)
    {
        if (supplied.Length is 0 or > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes ||
            confirmation.Length is 0 or > ProfileContainerPolicy.MaximumPassphraseUtf8Bytes)
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        byte[] snapshot = supplied.ToArray();
        _materials.Add(snapshot);
        byte[] confirmed = confirmation.ToArray();
        try
        {
            ProfileContainerPolicy.ValidatePassphrase(snapshot, creating: true);
            if (!CryptographicOperations.FixedTimeEquals(left: snapshot, right: confirmed))
                throw new ProfileException(ProfileFailureCode.InvalidPassphrase);
        }
        finally { CryptographicOperations.ZeroMemory(confirmed); }
    }

    internal void Serialize(Definition? definition, AnswerSnapshot? answers)
    {
        _schema = definition?.CanonicalBytes.ToArray() ?? [];
        _values = answers is null ? [] : AnswerSnapshotCodec.Serialize(answers);
    }

    internal ValueTask<string> ExecuteAsync(IJSInProcessObjectReference bridge, string channel, ProfileWorkerRequest command) =>
        bridge.InvokeAsync<string>("execute", channel,
            JsonSerializer.Serialize(command, ProfileWorkerJsonContext.Default.ProfileWorkerRequest),
            _data, _password, _schema, _values, _materials.ToArray());

    internal static ProfileWorkerReply Parse(string response, ProfileWorkerRequest command)
    {
        if (response.Length > ProfileContainerPolicy.MaximumContainerBytes)
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        ProfileWorkerReply reply = JsonSerializer.Deserialize(response, ProfileWorkerJsonContext.Default.ProfileWorkerReply)
            ?? throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (reply.Authority != command.Authority || reply.RequestId != command.RequestId)
            throw new ProfileException(ProfileFailureCode.ModeRestricted);
        return reply;
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_data);
        CryptographicOperations.ZeroMemory(_password);
        CryptographicOperations.ZeroMemory(_schema);
        CryptographicOperations.ZeroMemory(_values);
        foreach (byte[] bytes in _materials) CryptographicOperations.ZeroMemory(bytes);
        _data = _password = _schema = _values = [];
        _materials.Clear();
    }
}
