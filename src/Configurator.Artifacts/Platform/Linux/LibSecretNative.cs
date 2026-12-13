namespace Configurator.Artifacts.Profiles;

using System.Runtime.InteropServices;

internal static unsafe partial class LibSecretNative
{
    private const string Secret = "libsecret-1.so.0";
    private const string Glib = "libglib-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";
    private const string Gobject = "libgobject-2.0.so.0";

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_service_get_type")]
    internal static partial nuint ServiceType();
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_service_open")]
    internal static partial void ServiceOpen(nuint type, nint busName, int flags, nint cancellable,
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> callback, nint data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_service_open_finish")]
    internal static partial nint ServiceFinish(nint result, out nint error);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_service_search")]
    internal static partial void Search(nint service, nint schema, nint attributes, int flags, nint cancellable,
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> callback, nint data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_service_search_finish")]
    internal static partial nint SearchFinish(nint service, nint result, out nint error);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_collection_for_alias", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void CollectionForAlias(nint service, string alias, int flags, nint cancellable,
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> callback, nint data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_collection_for_alias_finish")]
    internal static partial nint CollectionFinish(nint result, out nint error);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_collection_get_locked")]
    internal static partial int CollectionLocked(nint collection);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_item_create", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void ItemCreate(nint collection, nint schema, nint attributes, string label,
        nint value, int flags, nint cancellable, delegate* unmanaged[Cdecl]<nint, nint, nint, void> callback, nint data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_item_create_finish")]
    internal static partial nint ItemCreateFinish(nint result, out nint error);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_item_get_locked")]
    internal static partial int ItemLocked(nint item);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_item_get_secret")]
    internal static partial nint ItemSecret(nint item);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_value_new", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint ValueNew(nint value, nint length, string contentType);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_value_get")]
    internal static partial nint ValueGet(nint value, out nuint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_value_unref")]
    internal static partial void ValueUnref(nint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Secret, EntryPoint = "secret_error_get_quark")]
    internal static partial uint SecretErrorQuark();

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Gio, EntryPoint = "g_cancellable_new")]
    internal static partial nint CancellableNew();
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Gio, EntryPoint = "g_cancellable_cancel")]
    internal static partial void CancellableCancel(nint cancellable);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Gio, EntryPoint = "g_io_error_quark")]
    internal static partial uint IoErrorQuark();
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Gio, EntryPoint = "g_dbus_error_quark")]
    internal static partial uint DbusErrorQuark();
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Gobject, EntryPoint = "g_object_unref")]
    internal static partial void ObjectUnref(nint value);

    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_main_context_new")]
    internal static partial nint ContextNew();
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_main_context_push_thread_default")]
    internal static partial void ContextPush(nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_main_context_iteration")]
    internal static partial int ContextIteration(nint context, int mayBlock);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_main_context_pop_thread_default")]
    internal static partial void ContextPop(nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_main_context_unref")]
    internal static partial void ContextUnref(nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_hash_table_new_full")]
    internal static partial nint HashNew(delegate* unmanaged[Cdecl]<nint, uint> hash,
        delegate* unmanaged[Cdecl]<nint, nint, int> equal, delegate* unmanaged[Cdecl]<nint, void> keyFree,
        delegate* unmanaged[Cdecl]<nint, void> valueFree);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_hash_table_insert")]
    internal static partial int HashInsert(nint table, nint key, nint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_hash_table_unref")]
    internal static partial void HashUnref(nint table);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_strdup", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Duplicate(string value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_str_hash")]
    internal static partial uint StringHash(nint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_str_equal")]
    internal static partial int StringEqual(nint left, nint right);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_free")]
    internal static partial void Free(nint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_list_free")]
    internal static partial void ListFree(nint list);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_error_matches")]
    internal static partial int ErrorMatches(nint error, uint domain, int code);
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    [LibraryImport(Glib, EntryPoint = "g_error_free")]
    internal static partial void ErrorFree(nint error);
}
