namespace Configurator.Artifacts.Profiles;

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Configurator.Core;

/// <summary>
/// Async libsecret ABI boundary. Each admitted operation owns its thread-default GLib context.
/// Thirty seconds requests GCancellable cancellation; it is not a physical completion deadline.
/// No unlock, replacement, deletion, subprocess, or fallback persistence is performed.
/// </summary>
internal sealed class LinuxLibSecretKeyringProvider : IOsKeyringNative
{
    public ValueTask<OsKeyringNativeResult> LookupAsync(Guid id, OsKeyringPurpose purpose, CancellationToken cancellationToken) =>
        RunAsync(id, purpose, default, creating: false, cancellationToken);

    public ValueTask<OsKeyringNativeResult> CreateAsync(Guid id, OsKeyringPurpose purpose,
        ReadOnlyMemory<byte> canonicalUtf8, CancellationToken cancellationToken) =>
        RunAsync(id, purpose, canonicalUtf8, creating: true, cancellationToken);

    private static async ValueTask<OsKeyringNativeResult> RunAsync(Guid id, OsKeyringPurpose purpose,
        ReadOnlyMemory<byte> value, bool creating, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
            return new OsKeyringNativeResult(OsKeyringStatus.UnsupportedPlatform);
        return await Task.Run(() =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            return NativeOperation.Run(id, purpose, value, creating, deadline.Token);
        }).ConfigureAwait(continueOnCapturedContext: false);
    }

    private sealed unsafe class NativeOperation
    {
        private enum Step { Service, Search, Collection, Create }
        private nint _context, _cancellable, _service, _attributes, _items, _collection, _value, _createdItem, _error, _result;
        private GCHandle _self;
        private Exception? _fatalCallbackError;
        private bool _pushed, _completed, _callbackFailed, _createStarted;
        private Step _step;

        internal static OsKeyringNativeResult Run(Guid id, OsKeyringPurpose purpose, ReadOnlyMemory<byte> value,
            bool creating, CancellationToken token)
        {
            var operation = new NativeOperation();
            try { return operation.Execute(id, purpose, value, creating, token); }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or
                BadImageFormatException or ExternalException)
            {
                // Containment reason: Keep native loader and libsecret failures inside the provider's Unavailable result.
                return operation.Failure(OsKeyringStatus.Unavailable);
            }
            // GLib requires the thread that pushed this context to pop it.
            finally { operation.Release(); }
        }

        private OsKeyringNativeResult Execute(Guid id, OsKeyringPurpose purpose, ReadOnlyMemory<byte> value,
            bool creating, CancellationToken token)
        {
            if (token.IsCancellationRequested) return Failure(OsKeyringStatus.Cancelled);
            _context = LibSecretNative.ContextNew();
            LibSecretNative.ContextPush(_context);
            _pushed = true;
            _cancellable = LibSecretNative.CancellableNew();
            _self = GCHandle.Alloc(this);
            // Wait for any concurrent cancellation callback before Release unrefs the cancellable.
            using var registration = token.Register(() => LibSecretNative.CancellableCancel(_cancellable));
            Wait(Step.Service);
            _service = _result;
            if (Error() is { } serviceError) return Failure(serviceError);
            if (_service == 0) return Failure(OsKeyringStatus.ServiceMissing);
            if (token.IsCancellationRequested) return Failure(OsKeyringStatus.Cancelled);

            _attributes = LibSecretNative.HashNew(&Hash, &Equal, keyFree: &Free, valueFree: &Free);
            Attribute(name: "xdg:schema", value: "org.islamu.configurator.ProfileKey");
            Attribute(name: "application", value: "org.islamu.configurator");
            Attribute(name: "key-id", value: id.ToString("N"));
            Attribute(name: "purpose", value: purpose == OsKeyringPurpose.NativeRecipient ? "native-recipient" : "comparison-key");
            return creating ? Create(value, token) : Lookup(token);
        }

        private OsKeyringNativeResult Lookup(CancellationToken token)
        {
            Wait(Step.Search);
            _items = _result;
            if (Error() is { } searchError) return Failure(searchError);
            if (token.IsCancellationRequested) return Failure(OsKeyringStatus.Cancelled);
            if (_items == 0) return Failure(OsKeyringStatus.Missing);
            nint item = Marshal.ReadIntPtr(_items);
            if (LibSecretNative.ItemLocked(item) != 0) return Failure(OsKeyringStatus.Locked);
            if (Marshal.ReadIntPtr(_items, nint.Size) != 0) return Failure(OsKeyringStatus.InvalidValue);
            _value = LibSecretNative.ItemSecret(item);
            if (_value == 0) return Failure(OsKeyringStatus.Unavailable);
            nint data = LibSecretNative.ValueGet(_value, out nuint length);
            if (data == 0 || length != 44) return Failure(OsKeyringStatus.InvalidValue);
            byte[] owned = new byte[44];
            Marshal.Copy(data, owned, startIndex: 0, length: owned.Length);
            return new(OsKeyringStatus.Success, owned);
        }

        private OsKeyringNativeResult Create(ReadOnlyMemory<byte> value, CancellationToken token)
        {
            Wait(Step.Collection);
            _collection = _result;
            if (Error() is { } collectionError) return Failure(collectionError);
            if (_collection == 0) return Failure(OsKeyringStatus.Unavailable);
            if (LibSecretNative.CollectionLocked(_collection) != 0) return Failure(OsKeyringStatus.Locked);
            if (token.IsCancellationRequested) return Failure(OsKeyringStatus.Cancelled);
            using (MemoryHandle pinned = value.Pin())
                _value = LibSecretNative.ValueNew(value: (nint)pinned.Pointer, length: value.Length, "text/plain; charset=utf-8");
            if (_value == 0) return Failure(OsKeyringStatus.Unavailable);
            Wait(Step.Create);
            _createdItem = _result;
            if (Error() is { } createError) return Failure(createError);
            if (_createdItem == 0) return Failure(OsKeyringStatus.Unavailable);
            return new(token.IsCancellationRequested ? OsKeyringStatus.Cancelled : OsKeyringStatus.Success,
                creation: OsKeyringCreation.Created);
        }

        private OsKeyringNativeResult Failure(OsKeyringStatus status) =>
            new(status, creation: _createStarted ? OsKeyringCreation.Uncertain : OsKeyringCreation.NotAttempted);

        private void Attribute(string name, string value) =>
            _ = LibSecretNative.HashInsert(table: _attributes, key: LibSecretNative.Duplicate(name), value: LibSecretNative.Duplicate(value));

        private void Wait(Step step)
        {
            _step = step;
            _completed = false;
            _result = 0;
            nint owner = GCHandle.ToIntPtr(_self);
            switch (step)
            {
                case Step.Service:
                    // An independent proxy cannot retain a previous operation's thread-default context.
                    LibSecretNative.ServiceOpen(LibSecretNative.ServiceType(), 0, 2, _cancellable, &Ready, owner); // OPEN_SESSION
                    break;
                case Step.Search:
                    LibSecretNative.Search(service: _service, schema: 0, attributes: _attributes, 2 | 8, _cancellable, &Ready, owner); // ALL | LOAD_SECRETS
                    break;
                case Step.Collection:
                    LibSecretNative.CollectionForAlias(_service, "default", 0, _cancellable, &Ready, owner);
                    break;
                case Step.Create:
                    _createStarted = true;
                    LibSecretNative.ItemCreate(collection: _collection, schema: 0, attributes: _attributes, "Configurator profile key", _value,
                        0, _cancellable, &Ready, owner); // NONE, never REPLACE
                    break;
            }
            while (!_completed) _ = LibSecretNative.ContextIteration(_context, 1);
            if (_fatalCallbackError is not null) ExceptionDispatchInfo.Throw(_fatalCallbackError);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Ready(nint source, nint result, nint data)
        {
            var owner = (NativeOperation)GCHandle.FromIntPtr(data).Target!;
            try
            {
                owner._result = owner._step switch
                {
                    Step.Service => LibSecretNative.ServiceFinish(result, out owner._error),
                    Step.Search => LibSecretNative.SearchFinish(service: source, result: result, out owner._error),
                    Step.Collection => LibSecretNative.CollectionFinish(result, out owner._error),
                    Step.Create => LibSecretNative.ItemCreateFinish(result, out owner._error),
                    _ => 0
                };
            }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Stop managed faults at the unmanaged libsecret callback and let its owner observe completion as failed.
                owner._callbackFailed = true;
            }
            catch (Exception exception) when (!ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Propagate runtime faults only after returning to the managed context loop.
                owner._fatalCallbackError = exception;
            }
            finally { owner._completed = true; }
        }

        private OsKeyringStatus? Error()
        {
            if (_callbackFailed) return OsKeyringStatus.Unavailable;
            if (_error == 0) return null;
            return MapNativeError();
        }

        private OsKeyringStatus MapNativeError()
        {
            uint secret = LibSecretNative.SecretErrorQuark();
            uint io = LibSecretNative.IoErrorQuark();
            uint dbus = LibSecretNative.DbusErrorQuark();
            if (LibSecretNative.ErrorMatches(_error, secret, 2) != 0) return OsKeyringStatus.Locked;
            if (LibSecretNative.ErrorMatches(_error, io, 19) != 0) return OsKeyringStatus.Cancelled;
            if (LibSecretNative.ErrorMatches(_error, io, 14) != 0 || LibSecretNative.ErrorMatches(_error, dbus, 9) != 0 ||
                LibSecretNative.ErrorMatches(_error, dbus, 10) != 0) return OsKeyringStatus.Denied;
            if (LibSecretNative.ErrorMatches(_error, dbus, 2) != 0 || LibSecretNative.ErrorMatches(_error, dbus, 3) != 0 ||
                LibSecretNative.ErrorMatches(_error, dbus, 11) != 0) return OsKeyringStatus.ServiceMissing;
            return OsKeyringStatus.Unavailable;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static uint Hash(nint value) => LibSecretNative.StringHash(value);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int Equal(nint left, nint right) => LibSecretNative.StringEqual(left: left, right: right);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Free(nint value) => LibSecretNative.Free(value);

        private void Release()
        {
            ReleaseSecrets();
            if (_attributes != 0) LibSecretNative.HashUnref(_attributes);
            if (_service != 0) LibSecretNative.ObjectUnref(_service);
            if (_cancellable != 0) LibSecretNative.ObjectUnref(_cancellable);
            if (_self.IsAllocated) _self.Free();
            if (_pushed) LibSecretNative.ContextPop(_context);
            if (_context != 0) LibSecretNative.ContextUnref(_context);
        }

        private void ReleaseSecrets()
        {
            if (_error != 0) LibSecretNative.ErrorFree(_error);
            if (_value != 0) LibSecretNative.ValueUnref(_value);
            if (_createdItem != 0) LibSecretNative.ObjectUnref(_createdItem);
            if (_collection != 0) LibSecretNative.ObjectUnref(_collection);
            if (_items != 0)
            {
                for (nint node = _items; node != 0; node = Marshal.ReadIntPtr(node, nint.Size))
                    LibSecretNative.ObjectUnref(Marshal.ReadIntPtr(node));
                LibSecretNative.ListFree(_items);
            }
        }
    }
}
