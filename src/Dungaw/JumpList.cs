using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Dungaw;

/// The taskbar's right-click menu: New tab and New private tab, each opening
/// Dungaw.exe with --new-tab or --new-private-tab (LaunchArgs), which a Dungaw
/// already open takes over. Installed copies only: the list belongs to the app
/// ID Velopack gives the shortcuts ("velopack." and the package's id), so the
/// taskbar finds it on the pinned icon and the running window alike.
///
/// The shell's own COM interfaces, through source-generated COM, which works in
/// the native (ahead-of-time compiled) build.
internal static partial class JumpList
{
    /// The app ID of the shortcuts the installer made; null for a copy that isn't installed.
    /// DUNGAW_JUMPLIST_APPID stands in for it, for checking the list on a copy that isn't installed.
    internal static string? AppId =>
        Velopack.Locators.VelopackLocator.IsCurrentSet && Velopack.Locators.VelopackLocator.Current.AppId is { Length: > 0 } id
            ? "velopack." + id
            : Environment.GetEnvironmentVariable("DUNGAW_JUMPLIST_APPID") is { Length: > 0 } test ? test : null;

    /// Writes the list, off the window's thread. Done at each start, so it follows
    /// the exe's path as updates move it.
    internal static void Update()
    {
        if (AppId is not { } appId || Environment.ProcessPath is not { } exe) return;
        var thread = new Thread(() =>
        {
            try { Write(appId, exe); App.Debug($"jump list: written for {appId}"); }
            catch (Exception e) { App.Debug("jump list: " + e.Message); }
        });
        // The shell's objects want a single-threaded apartment.
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    static readonly Guid CLSID_DestinationList = new("77F10CF0-3DB5-4966-B520-B7C54FD35ED6");
    static readonly Guid CLSID_EnumerableObjectCollection = new("2D3468C1-36A7-43B6-AC24-D3F02FD9607A");
    static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");
    const uint CLSCTX_INPROC_SERVER = 1;

    static unsafe void Write(string appId, string exe)
    {
        var list = Create<ICustomDestinationList>(CLSID_DestinationList);
        Check(list.SetAppID(appId));
        var objectArrayId = typeof(IObjectArray).GUID;
        Check(list.BeginList(out _, ref objectArrayId, out var removed));
        if (removed != 0) Marshal.Release(removed);
        try
        {
            var tasks = Create<IObjectCollection>(CLSID_EnumerableObjectCollection);
            AddTask(tasks, exe, LaunchArgs.NewTabFlag, "New tab", 0);
            AddTask(tasks, exe, LaunchArgs.NewPrivateTabFlag, "New private tab", 0);
            var tasksArray = ComInterfaceMarshaller<IObjectCollection>.ConvertToUnmanaged(tasks);
            try { Check(list.AddUserTasks((nint)tasksArray)); }
            finally { Marshal.Release((nint)tasksArray); }
            Check(list.CommitList());
        }
        catch
        {
            list.AbortList();
            throw;
        }
    }

    static unsafe void AddTask(IObjectCollection tasks, string exe, string arguments, string title, int icon)
    {
        var link = Create<IShellLinkW>(CLSID_ShellLink);
        Check(link.SetPath(exe));
        Check(link.SetArguments(arguments));
        Check(link.SetIconLocation(exe, icon));
        Check(link.SetDescription(title));
        // A task's name is the link's title property.
        var store = (IPropertyStore)link;
        var key = new PropertyKey { FormatId = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), PropertyId = 2 }; // PKEY_Title
        var value = new PropVariant { Type = 31 /* VT_LPWSTR */, Pointer = Marshal.StringToCoTaskMemUni(title) };
        try
        {
            Check(store.SetValue(&key, &value));
            Check(store.Commit());
        }
        finally { Marshal.FreeCoTaskMem(value.Pointer); }
        var unknown = ComInterfaceMarshaller<IShellLinkW>.ConvertToUnmanaged(link);
        try { Check(tasks.AddObject((nint)unknown)); }
        finally { Marshal.Release((nint)unknown); }
    }

    static readonly StrategyBasedComWrappers Wrappers = new();

    static T Create<T>(Guid clsid)
    {
        var iid = typeof(T).GUID;
        Check(CoCreateInstance(clsid, 0, CLSCTX_INPROC_SERVER, iid, out var pointer));
        try { return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None); }
        finally { Marshal.Release(pointer); }
    }

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint pointer);

    // ------------------------------------------------------------ the shell's interfaces

    [GeneratedComInterface]
    [Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E")]
    internal partial interface ICustomDestinationList
    {
        [PreserveSig] int SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        [PreserveSig] int BeginList(out uint minSlots, ref Guid iid, out nint removed);
        [PreserveSig] int AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string category, nint objectArray);
        [PreserveSig] int AppendKnownCategory(int category);
        [PreserveSig] int AddUserTasks(nint objectArray);
        [PreserveSig] int CommitList();
        [PreserveSig] int GetRemovedDestinations(ref Guid iid, out nint objects);
        [PreserveSig] int DeleteList([MarshalAs(UnmanagedType.LPWStr)] string? appId);
        [PreserveSig] int AbortList();
    }

    [GeneratedComInterface]
    [Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
    internal partial interface IObjectArray
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, ref Guid iid, out nint item);
    }

    /// IObjectArray's two methods first, as in its vtable.
    [GeneratedComInterface]
    [Guid("5632B1A4-E38A-400A-928A-D4CD63230295")]
    internal partial interface IObjectCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, ref Guid iid, out nint item);
        [PreserveSig] int AddObject(nint unknown);
        [PreserveSig] int AddFromArray(nint objectArray);
        [PreserveSig] int RemoveObjectAt(uint index);
        [PreserveSig] int Clear();
    }

    [GeneratedComInterface]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        [PreserveSig] int GetPath(nint file, int size, nint findData, uint flags);
        [PreserveSig] int GetIDList(out nint idList);
        [PreserveSig] int SetIDList(nint idList);
        [PreserveSig] int GetDescription(nint name, int size);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int GetWorkingDirectory(nint dir, int size);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        [PreserveSig] int GetArguments(nint args, int size);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        [PreserveSig] int GetHotkey(out ushort hotkey);
        [PreserveSig] int SetHotkey(ushort hotkey);
        [PreserveSig] int GetShowCmd(out int showCmd);
        [PreserveSig] int SetShowCmd(int showCmd);
        [PreserveSig] int GetIconLocation(nint path, int size, out int icon);
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        [PreserveSig] int Resolve(nint hwnd, uint flags);
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [GeneratedComInterface]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    internal unsafe partial interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, PropertyKey* key);
        [PreserveSig] int GetValue(PropertyKey* key, PropVariant* value);
        [PreserveSig] int SetValue(PropertyKey* key, PropVariant* value);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    /// PROPVARIANT, for a string only: its type, then the pointer, at the size
    /// Windows has it (24 bytes on 64-bit).
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
    }
}
