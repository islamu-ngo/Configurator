using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Build.Framework;

namespace Configurator.BuildCapture;

/// <summary>Describes only the inert first-party contract. SDK activation belongs after the native receipt.</summary>
public sealed class ReadWasmPropsCaptureFactory : ITaskFactory
{
    private IBuildEngine? _initializationHost;
    private PinnedJsonProfile? _profile;
    private PinnedJsonProfile Profile => _profile ?? throw new CaptureException("CAPTURE_JSON_INITIALIZATION_FAILED");
    public string FactoryName => nameof(ReadWasmPropsCaptureFactory);
    public Type TaskType => typeof(ReadWasmPropsCaptureTask);

    public bool Initialize(string taskName, IDictionary<string, TaskPropertyInfo> parameterGroup,
        string taskBody, IBuildEngine taskFactoryLoggingHost)
    {
        _profile = parameterGroup is { Count: 0 } && taskBody is not null && taskBody.Trim() == PinnedJsonProfile.Body
            ? PinnedJsonProfile.Find(taskName) : null;
        bool valid = _profile is not null;
        _initializationHost = valid ? taskFactoryLoggingHost : null;
        return valid;
    }

    public TaskPropertyInfo[] GetTaskParameters() =>
        Profile.Outputs.Select(name => new TaskPropertyInfo(name, typeof(ITaskItem[]), output: true, @required: false))
            .Append(new("JsonFilePath", typeof(string), output: false, @required: true)).ToArray();

    public ITask CreateTask(IBuildEngine taskFactoryLoggingHost) => new ReadWasmPropsCaptureTask(Profile,
        initializationHost: _initializationHost ?? throw new InvalidOperationException("CAPTURE_JSON_INITIALIZATION_FAILED"), creationHost: taskFactoryLoggingHost);
    public void CleanupTask(ITask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ((ReadWasmPropsCaptureTask)task).Dispose();
    }
}

/// <summary>
/// Retains native parameters without touching the SDK reader. The synchronous
/// native-context acknowledgement is required before loading any delegated code.
/// </summary>
internal sealed class ReadWasmPropsCaptureTask : IGeneratedTask, ICancelableTask, IDisposable
{
    private readonly object _gate = new();
    private readonly IBuildEngine _initializationHost;
    private readonly IBuildEngine _creationHost;
    private readonly PinnedJsonProfile _profile;
    private readonly ITaskItem[]?[] _outputs;
    private readonly bool[] _bound;
    private ITaskFactory? _factory;
    private ITask? _task;
    private Dictionary<string, TaskPropertyInfo>? _parameters;
    private ReaderContext? _context;
    private bool _cancelled;
    private bool _disposed;
    private bool _entered;

    internal ReadWasmPropsCaptureTask(PinnedJsonProfile profile, IBuildEngine initializationHost, IBuildEngine creationHost)
    {
        _profile = profile;
        _outputs = new ITaskItem[]?[profile.Outputs.Length];
        _bound = new bool[profile.Outputs.Length];
        _initializationHost = initializationHost;
        _creationHost = creationHost;
    }

    public IBuildEngine BuildEngine { get; set; } = null!;
    public ITaskHost HostObject { get; set; } = null!;
    private string JsonFilePath { get; set; } = "";

    public void SetPropertyValue(TaskPropertyInfo property, object value)
    {
        if (property.Name == nameof(JsonFilePath) && value is string path)
        {
            JsonFilePath = path;
            return;
        }
        int index = OutputIndex(property);
        CaptureSession.Require(value is null or ITaskItem[], "CAPTURE_JSON_SHAPE_UNSUPPORTED");
        _outputs[index] = (ITaskItem[]?)value;
        _bound[index] = true;
    }

    public object GetPropertyValue(TaskPropertyInfo property) =>
        property.Name == nameof(JsonFilePath) ? JsonFilePath : _outputs[OutputIndex(property)]!;

    private int OutputIndex(TaskPropertyInfo property)
    {
        int index = Array.IndexOf(_profile.Outputs, property.Name);
        CaptureSession.Require(index >= 0 && property.Output && property.PropertyType == typeof(ITaskItem[]),
            "CAPTURE_JSON_SHAPE_UNSUPPORTED");
        return index;
    }

    public bool Execute()
    {
        string token = Guid.NewGuid().ToString("N");
        JsonFactoryPermit? permit = null;
        bool succeeded = false;
        try
        {
            lock (_gate)
            {
                CaptureSession.Require(!_entered && !_disposed && !_cancelled, "CAPTURE_JSON_LIFETIME_INVALID");
                _entered = true;
            }
            var receipt = Exchange(phase: "freeze", token: token, Values(), succeeded: false);
            permit = JsonSerializer.Deserialize<JsonFactoryPermit>(receipt["permit"]
                ?? throw new CaptureException("CAPTURE_JSON_ACK_INVALID"), CaptureJson.Options)
                ?? throw new CaptureException("CAPTURE_JSON_ACK_INVALID");
            CaptureSession.Require(Path.GetFullPath(JsonFilePath) == permit.InputPath, "CAPTURE_JSON_INPUT_MISMATCH");
            CheckInputs(permit);
            lock (_gate)
            {
                CaptureSession.Require(!_cancelled, "CAPTURE_JSON_CANCELLED");
                string assemblyPath = permit.Tools.Single(tool => tool.Identity.Path == PinnedJsonProfile.Assembly
                    && tool.Identity.Sha256 == PinnedJsonProfile.AssemblyHash).PhysicalPath;
                _context = new ReaderContext(Path.GetDirectoryName(assemblyPath)!);
                var assembly = _context.LoadFromAssemblyPath(assemblyPath);
                var factoryType = assembly.GetType(PinnedJsonProfile.Factory, throwOnError: true)!;
                _factory = (ITaskFactory)Activator.CreateInstance(factoryType)!;
                var group = _profile.Outputs.ToDictionary(name => name,
                    name => new TaskPropertyInfo(name, typeof(ITaskItem[]), output: true, @required: false), StringComparer.Ordinal);
                CaptureSession.Require(_factory.Initialize(_profile.Name, group, "", _initializationHost),
                    "CAPTURE_JSON_INITIALIZATION_FAILED");
                _parameters = ValidateShape(_factory);
                _task = _factory.CreateTask(_creationHost);
                CaptureSession.Require(_task.GetType() == _factory.TaskType && _task is IGeneratedTask,
                    "CAPTURE_JSON_SHAPE_UNSUPPORTED");
                _task.BuildEngine = BuildEngine;
                _task.HostObject = HostObject;
                var generated = (IGeneratedTask)_task;
                generated.SetPropertyValue(_parameters["JsonFilePath"], JsonFilePath);
                for (int index = 0; index < _outputs.Length; index++)
                    if (_bound[index])
                        generated.SetPropertyValue(_parameters[_profile.Outputs[index]], _outputs[index]!);
            }
            bool executed = _task.Execute();
            lock (_gate)
            {
                for (int index = 0; index < _outputs.Length; index++)
                {
                    object? output = ((IGeneratedTask)_task).GetPropertyValue(_parameters![_profile.Outputs[index]]);
                    CaptureSession.Require(output is null or ITaskItem[], "CAPTURE_JSON_SHAPE_UNSUPPORTED");
                    _outputs[index] = (ITaskItem[]?)output;
                }
                succeeded = executed && !_cancelled;
            }
        }
        catch (Exception error) when (error is CaptureException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or TargetInvocationException or TypeLoadException
            or BadImageFormatException or JsonException)
        {
            Error(error is CaptureException capture ? capture.Code : "CAPTURE_JSON_EXECUTION_FAILED");
            succeeded = false;
        }
        finally
        {
            try
            {
                Dispose();
                if (permit is not null)
                {
                    CheckInputs(permit);
                    _ = Exchange(phase: "outcome", token: token, Values(), succeeded);
                }
            }
            catch (Exception error) when (error is CaptureException or IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or TargetInvocationException)
            {
                Error(error is CaptureException capture ? capture.Code : "CAPTURE_JSON_CLEANUP_FAILED");
                succeeded = false;
            }
        }
        return succeeded;
    }

    private Dictionary<string, string?> Exchange(string phase, string token, JsonFactoryValue[] values, bool succeeded)
    {
        string thread = Environment.CurrentManagedThreadId.ToString(CultureInfo.InvariantCulture);
        var fields = new Dictionary<string, string?>
        {
            ["phase"] = phase,
            ["reader"] = _profile.Name,
            ["token"] = token,
            ["thread"] = thread,
            ["assembly"] = GetType().Assembly.Location,
            ["type"] = GetType().FullName!,
            ["values"] = JsonSerializer.Serialize(values, CaptureJson.Options),
            ["succeeded"] = succeeded.ToString()
        };
        var request = new ExtendedCustomBuildEventArgs(PinnedJsonProfile.Event) { ExtendedMetadata = fields };
        BuildEngine.LogCustomEvent(request);
        CaptureSession.Require(request.BuildEventContext is not null
            && fields.GetValueOrDefault("ack-token") == token
            && fields.GetValueOrDefault("ack-context") == Context(request.BuildEventContext)
            && fields.GetValueOrDefault("ack-thread") == thread && fields.GetValueOrDefault("ack-count") == "1",
            "CAPTURE_JSON_ACK_INVALID");
        CaptureSession.Require(phase == "outcome" || fields.ContainsKey("permit"), "CAPTURE_JSON_ACK_INVALID");
        return fields;
    }

    internal static string Context(BuildEventContext? context) => context is null ? "none" :
        FormattableString.Invariant($"{context.SubmissionId}/{context.NodeId}/{context.EvaluationId}/{context.ProjectInstanceId}/{context.ProjectContextId}/{context.TargetId}/{context.TaskId}/{context.BuildRequestId}");

    private JsonFactoryValue[] Values() => _profile.Outputs.Select((name, index) =>
        new JsonFactoryValue(Name: name, Type: "Microsoft.Build.Framework.ITaskItem[]", _bound[index],
            JsonSerializer.SerializeToElement(_outputs[index]?.Select(item => new
            {
                item = item.ItemSpec,
                metadata = item.CloneCustomMetadata().Keys.Cast<string>().Order(StringComparer.Ordinal)
                    .Select(name => new { name, value = item.GetMetadata(name) }).ToArray()
            }).ToArray(), CaptureJson.Options)))
        .Append(new(Name: "JsonFilePath", Type: "System.String", Bound: true, JsonSerializer.SerializeToElement(JsonFilePath)))
        .OrderBy(value => value.Name, StringComparer.Ordinal).ToArray();

    private Dictionary<string, TaskPropertyInfo> ValidateShape(ITaskFactory factory)
    {
        var parameters = factory.GetTaskParameters().OrderBy(value => value.Name, StringComparer.Ordinal).ToArray();
        var expected = _profile.Contract("").Parameters;
        CaptureSession.Require(factory.TaskType.FullName == PinnedJsonProfile.RuntimeType
            && typeof(IGeneratedTask).IsAssignableFrom(factory.TaskType)
            && parameters.Length == expected.Length, "CAPTURE_JSON_SHAPE_UNSUPPORTED");
        for (int index = 0; index < expected.Length; index++)
        {
            var parameter = parameters[index];
            var contract = expected[index];
            CaptureSession.Require(parameter.Name == contract.Name && parameter.PropertyType.FullName == contract.Type
                && parameter.Output == contract.Output && parameter.Required == !contract.Output,
                "CAPTURE_JSON_SHAPE_UNSUPPORTED");
        }
        return parameters.ToDictionary(parameter => parameter.Name, StringComparer.Ordinal);
    }

    private static void CheckInputs(JsonFactoryPermit permit)
    {
        foreach (var input in permit.Tools.Append(new(permit.InputPath, permit.Input)))
        {
            CaptureSession.Unlinked(input.PhysicalPath);
            CaptureSession.Require(new FileInfo(input.PhysicalPath).Length == input.Identity.Length
                && CaptureSession.FileHash(input.PhysicalPath) == input.Identity.Sha256, "CAPTURE_JSON_INPUT_MUTATED");
        }
    }

    private void Error(string code) =>
        BuildEngine.LogErrorEvent(new BuildErrorEventArgs(subcategory: "", code: code, @file: "", lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0, message: code, helpKeyword: "", senderName: _profile.Name));

    public void Cancel()
    {
        lock (_gate)
        {
            _cancelled = true;
            if (_task is ICancelableTask cancellable) cancellable.Cancel();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_task is not null) _factory!.CleanupTask(_task);
            }
            finally
            {
                _task = null;
                _factory = null;
                _parameters = null;
                _context?.Unload();
                _context = null;
            }
        }
        GC.SuppressFinalize(this);
    }

    private sealed class ReaderContext(string directory) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(ITask).Assembly.GetName().Name) return typeof(ITask).Assembly;
            if (name.Name == typeof(Microsoft.Build.Utilities.Task).Assembly.GetName().Name)
                return typeof(Microsoft.Build.Utilities.Task).Assembly;
            string path = Path.Combine(path1: directory, path2: name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
    }
}
