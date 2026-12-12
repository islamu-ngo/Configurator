namespace Configurator.Presentation;

[Flags]
internal enum WorkspaceNotifications
{
    None = 0,
    Result = 1,
    Output = 2,
    IsBusy = 4,
    IsTerminated = 8,
    IsActive = 16
}

internal readonly record struct WorkspaceState
{
    internal required object? Result { get; init; }
    internal required ReadOnlyMemory<byte> Output { get; init; }
    internal required bool IsBusy { get; init; }
    internal required bool IsTerminated { get; init; }
    internal required bool IsActive { get; init; }

    public override string ToString() => nameof(WorkspaceState);

    internal WorkspaceNotifications ChangesSince(WorkspaceState previous) =>
        (ReferenceEquals(objA: previous.Result, objB: Result) ? WorkspaceNotifications.None : WorkspaceNotifications.Result) |
        (previous.Output.Equals(Output) ? WorkspaceNotifications.None : WorkspaceNotifications.Output) |
        (previous.IsBusy == IsBusy ? WorkspaceNotifications.None : WorkspaceNotifications.IsBusy) |
        (previous.IsTerminated == IsTerminated ? WorkspaceNotifications.None : WorkspaceNotifications.IsTerminated) |
        (previous.IsActive == IsActive ? WorkspaceNotifications.None : WorkspaceNotifications.IsActive);
}
