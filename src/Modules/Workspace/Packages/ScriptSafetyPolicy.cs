using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Safety policy lists for sandboxed C# behavior scripts.</summary>
internal static class ScriptSafetyPolicy
{
    internal static readonly string[] BannedNamespacePrefixes =
    [
        "System.Net",
        "System.Runtime.Loader",
        "System.Reflection.Emit",
        "System.Runtime.InteropServices",
        "System.Runtime.CompilerServices.Unsafe",
        "System.IO.Pipes",
        "System.IO.MemoryMappedFiles",
        "Microsoft.Orleans",
        "Orleans",
        "DigitalBrain.Runtime.Orleans",
        "Microsoft.Win32",
        "Microsoft.CSharp.RuntimeBinder",
        "System.Linq.Expressions",
    ];

    internal static readonly string[] BannedTypePrefixes =
    [
        "System.IO.File",
        "System.IO.Directory",
        "System.IO.FileInfo",
        "System.IO.DirectoryInfo",
        "System.IO.FileStream",
        "System.IO.StreamReader",
        "System.IO.StreamWriter",
        "System.IO.FileSystemWatcher",
        "System.IO.DriveInfo",
        "System.IO.RandomAccess",
        "System.Diagnostics.Process",
        "System.Net.",
        "System.Runtime.Loader.",
        "System.Reflection.Emit",
        "System.Reflection.Assembly",
        "System.Runtime.InteropServices.Marshal",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Runtime.InteropServices.DllImportAttribute",
        "System.Runtime.InteropServices.LibraryImportAttribute",
        "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute",
        "System.Runtime.CompilerServices.Unsafe",
        "System.Activator",
        "System.AppDomain",
        "System.AppContext",
        "System.Threading.Thread",
        "System.Threading.ThreadPool",
        "System.Threading.Timer",
        "System.Timers.",
        "System.Linq.Expressions.",
        "Microsoft.Orleans",
        "Orleans.",
        "DigitalBrain.Runtime.Orleans",
        "Microsoft.CSharp.RuntimeBinder.",
    ];

    internal static readonly HashSet<string> AllowedSystemIoTypes = new(StringComparer.Ordinal)
    {
        "System.IO.MemoryStream",
        "System.IO.Stream",
        "System.IO.TextWriter",
        "System.IO.StringWriter",
        "System.IO.StringReader",
        "System.IO.SeekOrigin",
        "System.IO.IOException",
    };

    internal static readonly HashSet<string> BannedEnvironmentMembers = new(StringComparer.Ordinal)
    {
        "GetEnvironmentVariable",
        "GetEnvironmentVariables",
        "SetEnvironmentVariable",
        "Exit",
        "FailFast",
    };

    internal static readonly HashSet<string> BannedTypeMembers = new(StringComparer.Ordinal)
    {
        "GetType",
        "InvokeMember",
        "MakeGenericType",
        "TypeHandle",
    };

    internal static readonly HashSet<string> BannedDelegateMembers = new(StringComparer.Ordinal)
    {
        "CreateDelegate",
        "DynamicInvoke",
    };

    internal static readonly HashSet<string> BannedRuntimeHelpersMembers = new(StringComparer.Ordinal)
    {
        "Box",
        "GetUninitializedObject",
    };

    internal static readonly HashSet<string> ForbiddenOrleansShortNames = new(StringComparer.Ordinal)
    {
        "IGrainFactory",
        "IClusterClient",
        "SiloHost",
        "SiloNeurons",
        "GrainId",
    };

}
