namespace Configurator.Browser.Interop.Workers;

using Configurator.Core.Profiles;

/// <summary>Primary and recovery clients share a single worker-operation budget.</summary>
internal static class ProfileWorkerAdmission
{
    private static int _admittedOperation;

    internal static void Reserve(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref _admittedOperation, value: 1, comparand: 0) != 0)
            throw new ProfileException(ProfileFailureCode.Busy);
    }

    internal static void Release() => Volatile.Write(ref _admittedOperation, 0);
}
