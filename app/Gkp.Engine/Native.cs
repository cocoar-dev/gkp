using System.Reflection;
using System.Runtime.InteropServices;

namespace Gkp.Engine;

/// <summary>Memory of the engine. It goes back through <see cref="Native.Free"/> exactly once.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeBuffer
{
    public nint Data;
    public nuint Length;
}

/// <summary>The C interface of <c>crates/gkp-ffi/src/lib.rs</c>.</summary>
internal static unsafe partial class Native
{
    internal const uint AbiVersion = 1;
    internal const int Ok = 0;
    internal const int Invalid = 1;

    private const string Library = "gkp_engine";

    static Native() => NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, Resolve);

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Library)
        {
            return 0;
        }

        var file = OperatingSystem.IsMacOS() ? "libgkp_engine.dylib" : OperatingSystem.IsWindows() ? "gkp_engine.dll" : "libgkp_engine.so";
        var packaged = Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeInformation.RuntimeIdentifier, "native", file);
        return File.Exists(packaged) ? NativeLibrary.Load(packaged) : 0;
    }

    [LibraryImport(Library, EntryPoint = "gkp_engine_abi_version")]
    internal static partial uint GetAbiVersion();

    [LibraryImport(Library, EntryPoint = "gkp_engine_rules_version")]
    internal static partial NativeBuffer GetRulesVersion();

    [LibraryImport(Library, EntryPoint = "gkp_engine_call")]
    internal static partial int Call(byte* operation, nuint operationLength, byte* request, nuint requestLength, out NativeBuffer output);

    [LibraryImport(Library, EntryPoint = "gkp_engine_free")]
    internal static partial void Free(NativeBuffer buffer);
}
