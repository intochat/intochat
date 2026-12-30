using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox;

public static class PeAssemblyVerifier
{
    public const int MaxAssemblyBytes = 1024 * 1024;

    private static readonly FrozenSet<string> AdmittedAssemblies = FrozenSet.ToFrozenSet(
    [
        "IntoChat",
        "IntoChat.Sdk.Orleans",
        "IntoChat.Sdk.Secrets",
        "IntoChat.Sdk.Connectors",
        "IntoChat.Sdk.Settings",
        "IntoChat.Sdk.Identity",
        "IntoChat.Sdk.Cloud",
        "IntoChat.Sdk.UI",
        "IntoChat.Sdk.AI",
        "IntoChat.Sdk.Storage",
        "IntoChat.Sdk.Data",
        "IntoChat.Sdk.Memory",
        "IntoChat.Sdk.Tools",
        "IntoChat.Sdk.Sandbox",
        "DigitalBrain",
        "Orleans.Core.Abstractions",
        "Microsoft.Extensions.Logging.Abstractions",
        "netstandard",
        "mscorlib",
        "System",
        "System.Private.CoreLib",
        "System.Runtime",
        "System.Collections",
        "System.Collections.Concurrent",
        "System.Collections.Immutable",
        "System.Linq",
        "System.Memory",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Threading",
        "System.Threading.Tasks",
    ], StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> CoreBclAssemblies = FrozenSet.ToFrozenSet(
    [
        "System.Private.CoreLib",
        "System.Runtime",
        "System",
        "mscorlib",
        "netstandard",
    ], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Defense-in-depth explicit rejection list for high-risk core types that must never be admitted
    /// even if a broader namespace prefix were ever added.
    /// </summary>
    private static readonly FrozenSet<string> ExplicitlyForbiddenCoreTypes = FrozenSet.ToFrozenSet(
    [
        "System.AppDomain",
        "System.AppContext",
        "System.Activator",
        "System.Environment",
        "System.Reflection.Assembly",
        "System.Runtime.CompilerServices.Unsafe",
        "System.Runtime.InteropServices.Marshal",
        "System.Runtime.InteropServices.GCHandle",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Runtime.Loader.AssemblyLoadContext",
        "System.Diagnostics.Process",
        "System.Net.Http.HttpClient",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllowedCoreBclNamespacePrefixes = FrozenSet.ToFrozenSet(
    [
        "System.Buffers",
        "System.Collections",
        "System.Collections.Concurrent",
        "System.Collections.Generic",
        "System.Collections.Immutable",
        "System.Collections.ObjectModel",
        "System.Diagnostics.CodeAnalysis",
        "System.Linq",
        "System.Numerics",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Threading.Tasks",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllowedCoreBclTypes = FrozenSet.ToFrozenSet(
    [
        // Primitives, core value types, delegates, and language runtime fundamentals
        "System.Object",
        "System.ValueType",
        "System.Enum",
        "System.Void",
        "System.Boolean",
        "System.Byte",
        "System.SByte",
        "System.Int16",
        "System.UInt16",
        "System.Int32",
        "System.UInt32",
        "System.Int64",
        "System.UInt64",
        "System.IntPtr",
        "System.UIntPtr",
        "System.Single",
        "System.Double",
        "System.Decimal",
        "System.Char",
        "System.String",
        "System.Array",
        "System.Delegate",
        "System.MulticastDelegate",
        "System.Attribute",
        "System.AttributeTargets",
        "System.AttributeUsageAttribute",
        "System.FlagsAttribute",
        "System.ObsoleteAttribute",
        "System.ParamArrayAttribute",
        "System.Type",
        "System.RuntimeTypeHandle",
        "System.RuntimeFieldHandle",
        "System.RuntimeMethodHandle",
        "System.Nullable",
        "System.Nullable`1",
        "System.Span`1",
        "System.ReadOnlySpan`1",
        "System.Memory`1",
        "System.ReadOnlyMemory`1",
        "System.ArraySegment`1",
        "System.Index",
        "System.Range",
        "System.MemoryExtensions",
        "System.Guid",
        "System.DateTime",
        "System.DateTimeKind",
        "System.DateTimeOffset",
        "System.DateOnly",
        "System.TimeOnly",
        "System.TimeSpan",
        "System.TimeZoneInfo",
        "System.TimeProvider",
        "System.DayOfWeek",
        "System.Uri",
        "System.UriBuilder",
        "System.UriKind",
        "System.UriPartial",
        "System.Version",
        "System.Math",
        "System.MathF",
        "System.MidpointRounding",
        "System.Convert",
        "System.Base64FormattingOptions",
        "System.BitConverter",
        "System.Buffer",
        "System.HashCode",
        "System.Random",
        "System.StringComparison",
        "System.StringComparer",
        "System.StringSplitOptions",
        "System.FormattableString",
        "System.IAsyncDisposable",
        "System.IDisposable",
        "System.ICloneable",
        "System.IComparable",
        "System.IComparable`1",
        "System.IEquatable`1",
        "System.IFormattable",
        "System.ISpanFormattable",
        "System.IUtf8SpanFormattable",
        "System.IParsable`1",
        "System.ISpanParsable`1",
        "System.IFormatProvider",
        "System.IObservable`1",
        "System.IObserver`1",
        "System.IProgress`1",
        "System.Progress`1",
        "System.Lazy`1",
        "System.EventArgs",
        "System.EventHandler",
        "System.EventHandler`1",
        "System.Comparison`1",
        "System.Converter`2",
        "System.Predicate`1",
        "System.Action",
        "System.Action`1",
        "System.Action`2",
        "System.Action`3",
        "System.Action`4",
        "System.Action`5",
        "System.Action`6",
        "System.Action`7",
        "System.Action`8",
        "System.Action`9",
        "System.Action`10",
        "System.Action`11",
        "System.Action`12",
        "System.Action`13",
        "System.Action`14",
        "System.Action`15",
        "System.Action`16",
        "System.Func`1",
        "System.Func`2",
        "System.Func`3",
        "System.Func`4",
        "System.Func`5",
        "System.Func`6",
        "System.Func`7",
        "System.Func`8",
        "System.Func`9",
        "System.Func`10",
        "System.Func`11",
        "System.Func`12",
        "System.Func`13",
        "System.Func`14",
        "System.Func`15",
        "System.Func`16",
        "System.Func`17",
        "System.Tuple",
        "System.Tuple`1",
        "System.Tuple`2",
        "System.Tuple`3",
        "System.Tuple`4",
        "System.Tuple`5",
        "System.Tuple`6",
        "System.Tuple`7",
        "System.Tuple`8",
        "System.ValueTuple",
        "System.ValueTuple`1",
        "System.ValueTuple`2",
        "System.ValueTuple`3",
        "System.ValueTuple`4",
        "System.ValueTuple`5",
        "System.ValueTuple`6",
        "System.ValueTuple`7",
        "System.ValueTuple`8",

        // Standard exceptions
        "System.Exception",
        "System.SystemException",
        "System.AggregateException",
        "System.ArgumentException",
        "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException",
        "System.ArithmeticException",
        "System.DivideByZeroException",
        "System.FormatException",
        "System.IndexOutOfRangeException",
        "System.InvalidCastException",
        "System.InvalidOperationException",
        "System.KeyNotFoundException",
        "System.NotImplementedException",
        "System.NotSupportedException",
        "System.NullReferenceException",
        "System.ObjectDisposedException",
        "System.OperationCanceledException",
        "System.OverflowException",
        "System.TimeoutException",

        // Text & Globalization
        "System.Text.Encoding",
        "System.Text.UTF8Encoding",
        "System.Text.UnicodeEncoding",
        "System.Text.ASCIIEncoding",
        "System.Text.StringBuilder",
        "System.Text.Rune",
        "System.Text.CompositeFormat",
        "System.Globalization.CultureInfo",
        "System.Globalization.CompareOptions",
        "System.Globalization.DateTimeStyles",
        "System.Globalization.NumberStyles",
        "System.Globalization.NumberFormatInfo",
        "System.Globalization.DateTimeFormatInfo",

        // Safe Threading primitives (no raw Thread creation)
        "System.Threading.CancellationToken",
        "System.Threading.CancellationTokenRegistration",
        "System.Threading.CancellationTokenSource",
        "System.Threading.Interlocked",
        "System.Threading.Monitor",
        "System.Threading.SemaphoreSlim",
        "System.Threading.Lock",
        "System.Threading.Timeout",
        "System.Threading.PeriodicTimer",

        // Diagnostics (safe timing & compiler attributes only)
        "System.Diagnostics.Stopwatch",
        "System.Diagnostics.DebuggableAttribute",
        "System.Diagnostics.DebuggableAttribute+DebuggingModes",
        "System.Diagnostics.DebuggerBrowsableAttribute",
        "System.Diagnostics.DebuggerBrowsableState",
        "System.Diagnostics.DebuggerDisplayAttribute",
        "System.Diagnostics.DebuggerHiddenAttribute",
        "System.Diagnostics.DebuggerNonUserCodeAttribute",
        "System.Diagnostics.DebuggerStepThroughAttribute",

        // Compiler-emitted assembly metadata attributes (no reflection discovery or invocation)
        "System.Reflection.AssemblyCompanyAttribute",
        "System.Reflection.AssemblyConfigurationAttribute",
        "System.Reflection.AssemblyFileVersionAttribute",
        "System.Reflection.AssemblyInformationalVersionAttribute",
        "System.Reflection.AssemblyMetadataAttribute",
        "System.Reflection.AssemblyProductAttribute",
        "System.Reflection.AssemblyTitleAttribute",
        "System.Reflection.AssemblyVersionAttribute",
        "System.Reflection.DefaultMemberAttribute",

        // Versioning attributes emitted by Roslyn
        "System.Runtime.Versioning.TargetFrameworkAttribute",

        // Safe compiler services types required for C# language features (excluding Unsafe)
        "System.Runtime.CompilerServices.AsyncIteratorMethodBuilder",
        "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute",
        "System.Runtime.CompilerServices.AsyncMethodBuilderAttribute",
        "System.Runtime.CompilerServices.AsyncStateMachineAttribute",
        "System.Runtime.CompilerServices.AsyncTaskMethodBuilder",
        "System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1",
        "System.Runtime.CompilerServices.AsyncValueTaskMethodBuilder",
        "System.Runtime.CompilerServices.AsyncValueTaskMethodBuilder`1",
        "System.Runtime.CompilerServices.AsyncVoidMethodBuilder",
        "System.Runtime.CompilerServices.CallerArgumentExpressionAttribute",
        "System.Runtime.CompilerServices.CallerFilePathAttribute",
        "System.Runtime.CompilerServices.CallerLineNumberAttribute",
        "System.Runtime.CompilerServices.CallerMemberNameAttribute",
        "System.Runtime.CompilerServices.CollectionBuilderAttribute",
        "System.Runtime.CompilerServices.CompilationRelaxationsAttribute",
        "System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute",
        "System.Runtime.CompilerServices.CompilerGeneratedAttribute",
        "System.Runtime.CompilerServices.ConfiguredCancelableAsyncEnumerable`1",
        "System.Runtime.CompilerServices.ConfiguredCancelableAsyncEnumerable`1+Enumerator",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable+ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter",
        "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler",
        "System.Runtime.CompilerServices.EnumeratorCancellationAttribute",
        "System.Runtime.CompilerServices.ExtensionAttribute",
        "System.Runtime.CompilerServices.FormattableStringFactory",
        "System.Runtime.CompilerServices.IAsyncStateMachine",
        "System.Runtime.CompilerServices.INotifyCompletion",
        "System.Runtime.CompilerServices.ICriticalNotifyCompletion",
        "System.Runtime.CompilerServices.InlineArrayAttribute",
        "System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute",
        "System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute",
        "System.Runtime.CompilerServices.IsByRefLikeAttribute",
        "System.Runtime.CompilerServices.IsExternalInit",
        "System.Runtime.CompilerServices.IsReadOnlyAttribute",
        "System.Runtime.CompilerServices.IteratorStateMachineAttribute",
        "System.Runtime.CompilerServices.ITuple",
        "System.Runtime.CompilerServices.MethodImplAttribute",
        "System.Runtime.CompilerServices.MethodImplOptions",
        "System.Runtime.CompilerServices.NullableAttribute",
        "System.Runtime.CompilerServices.NullableContextAttribute",
        "System.Runtime.CompilerServices.NullablePublicOnlyAttribute",
        "System.Runtime.CompilerServices.ParamCollectionAttribute",
        "System.Runtime.CompilerServices.RefSafetyRulesAttribute",
        "System.Runtime.CompilerServices.RequiredMemberAttribute",
        "System.Runtime.CompilerServices.RuntimeCompatibilityAttribute",
        "System.Runtime.CompilerServices.RuntimeHelpers",
        "System.Runtime.CompilerServices.ScopedRefAttribute",
        "System.Runtime.CompilerServices.StateMachineAttribute",
        "System.Runtime.CompilerServices.SwitchExpressionException",
        "System.Runtime.CompilerServices.TaskAwaiter",
        "System.Runtime.CompilerServices.TaskAwaiter`1",
        "System.Runtime.CompilerServices.TupleElementNamesAttribute",
        "System.Runtime.CompilerServices.ValueTaskAwaiter",
        "System.Runtime.CompilerServices.ValueTaskAwaiter`1",
        "System.Runtime.CompilerServices.YieldAwaitable",
        "System.Runtime.CompilerServices.YieldAwaitable+YieldAwaiter",
    ], StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, FrozenSet<string>> RestrictedCoreBclTypeMembers =
        new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
        {
            ["System.Type"] = FrozenSet.ToFrozenSet(
            [
                "GetTypeFromHandle",
                "get_Name",
                "Name",
                "get_FullName",
                "FullName",
                "get_Namespace",
                "Namespace",
                "Equals",
                "GetHashCode",
                "ToString",
                "op_Equality",
                "op_Inequality",
            ], StringComparer.Ordinal),
            ["System.Delegate"] = FrozenSet.ToFrozenSet(
            [
                ".ctor",
                "Combine",
                "Remove",
                "Equals",
                "GetHashCode",
                "op_Equality",
                "op_Inequality",
            ], StringComparer.Ordinal),
            ["System.MulticastDelegate"] = FrozenSet.ToFrozenSet(
            [
                ".ctor",
                "Combine",
                "Remove",
                "Equals",
                "GetHashCode",
                "op_Equality",
                "op_Inequality",
            ], StringComparer.Ordinal),
            ["System.Runtime.CompilerServices.RuntimeHelpers"] = FrozenSet.ToFrozenSet(
            [
                "InitializeArray",
                "GetSubArray",
                "IsReferenceOrContainsReferences",
                "GetHashCode",
                "OffsetToStringData",
                "get_OffsetToStringData",
                "EnsureSufficientExecutionStack",
                "TryEnsureSufficientExecutionStack",
            ], StringComparer.Ordinal),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool IsCoreBclAssembly(string? assemblyName)
        => !string.IsNullOrWhiteSpace(assemblyName) && CoreBclAssemblies.Contains(assemblyName);

    public static bool IsExplicitlyForbiddenType(string fullTypeName)
        => ExplicitlyForbiddenCoreTypes.Contains(fullTypeName);

    public static bool IsCoreBclTypeAllowed(string fullTypeName)
    {
        if (string.IsNullOrWhiteSpace(fullTypeName) || ExplicitlyForbiddenCoreTypes.Contains(fullTypeName))
        {
            return false;
        }

        if (AllowedCoreBclTypes.Contains(fullTypeName))
        {
            return true;
        }

        // Allow nested types of explicitly allowed core types (e.g. TimeZoneInfo+AdjustmentRule)
        var plusIdx = fullTypeName.IndexOf('+', StringComparison.Ordinal);
        if (plusIdx > 0 && AllowedCoreBclTypes.Contains(fullTypeName[..plusIdx]))
        {
            return true;
        }

        foreach (var prefix in AllowedCoreBclNamespacePrefixes)
        {
            if (fullTypeName.StartsWith(prefix + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsCoreBclMemberAllowed(string fullTypeName, string memberName)
    {
        if (!IsCoreBclTypeAllowed(fullTypeName))
        {
            return false;
        }

        if (RestrictedCoreBclTypeMembers.TryGetValue(fullTypeName, out var allowedMembers))
        {
            return allowedMembers.Contains(memberName);
        }

        return true;
    }

    public static bool IsAssemblyAllowed(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        if (AdmittedAssemblies.Contains(assemblyName))
        {
            return true;
        }

        if (IsRestrictedContractName(assemblyName))
        {
            return false;
        }

        return IsTrustedAdmittedContractAssembly(assemblyName, AppContext.BaseDirectory);
    }

    public static bool IsRestrictedContractName(string assemblyName)
        => assemblyName.Contains(".Identity.", StringComparison.OrdinalIgnoreCase)
            || assemblyName.Contains(".Auth.", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "IntoChat.Identity.Contracts", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Verifies that a contract assembly exists in the trusted Kernel-shipped directory,
    /// carries <c>[AssemblyMetadata("IntoChat.ContractsHost", "true")]</c>, and does NOT carry
    /// <see cref="IntoChatOSRestrictedContractAttribute"/>.
    /// </summary>
    public static bool IsTrustedAdmittedContractAssembly(string assemblyName, string trustedDirectory, string? expectedSha256 = null)
    {
        if (string.IsNullOrWhiteSpace(assemblyName) || IsRestrictedContractName(assemblyName))
        {
            return false;
        }

        // Prevent path traversal in assembly names
        if (assemblyName.IndexOfAny(['/', '\\', ':', '*']) >= 0 || assemblyName.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var candidatePath = Path.Combine(trustedDirectory, assemblyName + ".dll");
        if (!File.Exists(candidatePath))
        {
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(candidatePath);
            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actualSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return false;
            }

            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                return false;
            }

            var hasContractsHostMetadata = false;
            foreach (var attrHandle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                var attrTypeName = GetAttributeTypeFullName(reader, attr);
                if (string.Equals(attrTypeName, typeof(IntoChatOSRestrictedContractAttribute).FullName, StringComparison.Ordinal))
                {
                    return false;
                }

                if (string.Equals(attrTypeName, typeof(AssemblyMetadataAttribute).FullName, StringComparison.Ordinal))
                {
                    var blob = reader.GetBlobReader(attr.Value);
                    if (blob.Length >= 4 && blob.ReadUInt16() == 0x0001)
                    {
                        var key = blob.ReadSerializedString();
                        var value = blob.ReadSerializedString();
                        if (string.Equals(key, "IntoChat.ContractsHost", StringComparison.Ordinal)
                            && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                        {
                            hasContractsHostMetadata = true;
                        }
                    }
                }
            }

            return hasContractsHostMetadata;
        }
        catch
        {
            return false;
        }
    }

    public static string CanonicalPublisherPrefix(string publisherId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisherId);
        var trimmed = publisherId.Trim();
        if (string.Equals(trimmed, "intochat", StringComparison.OrdinalIgnoreCase))
        {
            return "IntoChat";
        }

        if (string.Equals(trimmed, "1password", StringComparison.OrdinalIgnoreCase))
        {
            return "OnePassword";
        }

        var parts = trimmed.Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder();
        foreach (var part in parts)
        {
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1)
            {
                sb.Append(part[1..]);
            }
        }

        return sb.Length > 0 && char.IsDigit(sb[0]) ? "_" + sb : sb.ToString();
    }

    public static string[] VerifyPublisherNamespaceIsolation(ReadOnlySpan<byte> peBytes, string publisherId)
    {
        if (peBytes.IsEmpty)
        {
            return ["Compiled assembly image is empty."];
        }

        if (string.IsNullOrWhiteSpace(publisherId))
        {
            return ["Publisher identifier is required for namespace isolation verification."];
        }

        var expectedPrefix = CanonicalPublisherPrefix(publisherId);
        var expectedSoftwareRoot = expectedPrefix + ".Software";
        var isFirstParty = string.Equals(publisherId.Trim(), "intochat", StringComparison.OrdinalIgnoreCase);
        var errors = new List<string>();

        try
        {
            using var stream = new MemoryStream(peBytes.ToArray(), writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return ["Compiled PE image does not contain CLI metadata."];
            }

            var reader = pe.GetMetadataReader();
            foreach (var handle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(handle);
                var typeName = reader.GetString(type.Name);
                var ns = reader.GetString(type.Namespace);
                if (string.IsNullOrEmpty(ns)
                    || string.Equals(typeName, "<Module>", StringComparison.Ordinal)
                    || typeName.StartsWith("<", StringComparison.Ordinal)
                    || ns.StartsWith("OrleansCodeGen", StringComparison.Ordinal)
                    || ns.StartsWith("IntoChat.Generated", StringComparison.Ordinal)
                    || ns.StartsWith("System.Text.RegularExpressions.Generated", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.AspNetCore.Http.Generated", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.Extensions.Configuration.Binder.SourceGeneration", StringComparison.Ordinal)
                    || ns.StartsWith("Xunit.AutoGenerated", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!isFirstParty
                    && (string.Equals(ns, "IntoChat", StringComparison.OrdinalIgnoreCase)
                        || ns.StartsWith("IntoChat.", StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add($"Publisher '{publisherId}' is forbidden from declaring types in reserved namespace '{ns}' ({typeName}).");
                    continue;
                }

                if (!string.Equals(ns, expectedSoftwareRoot, StringComparison.Ordinal)
                    && !ns.StartsWith(expectedSoftwareRoot + ".", StringComparison.Ordinal))
                {
                    errors.Add($"Publisher '{publisherId}' must declare types under '{expectedSoftwareRoot}.*', found '{ns}.{typeName}'.");
                }
            }
        }
        catch (BadImageFormatException ex)
        {
            errors.Add($"Malformed PE assembly metadata: {ex.Message}");
        }

        return [.. errors];
    }

    public static string[] VerifyAdmittedSurfaceAndNoPInvoke(ReadOnlySpan<byte> peBytes)
    {
        if (peBytes.IsEmpty)
        {
            return ["Compiled assembly image is empty."];
        }

        if (peBytes.Length > MaxAssemblyBytes)
        {
            return [$"Compiled assembly is {peBytes.Length} bytes, exceeding the {MaxAssemblyBytes}-byte (1 MiB) cap."];
        }

        var errors = new List<string>();
        try
        {
            using var stream = new MemoryStream(peBytes.ToArray(), writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return ["Compiled PE image does not contain CLI metadata."];
            }

            VerifyMetadata(pe.GetMetadataReader(), errors);
        }
        catch (BadImageFormatException ex)
        {
            errors.Add($"Malformed PE assembly metadata: {ex.Message}");
        }

        return [.. errors];
    }

    private static void VerifyMetadata(MetadataReader reader, List<string> errors)
    {
        if (!reader.IsAssembly)
        {
            errors.Add("Compiled CLI metadata image is not a valid managed assembly.");
        }

        foreach (var handle in reader.AssemblyReferences)
        {
            var asmRef = reader.GetAssemblyReference(handle);
            var refName = reader.GetString(asmRef.Name);
            if (!IsAssemblyAllowed(refName))
            {
                errors.Add($"Referenced assembly '{refName}' is not permitted by PeAssemblyVerifier.");
            }
        }

        foreach (var handle in reader.TypeReferences)
        {
            var (asmName, fullName) = ResolveTypeReference(reader, handle);
            if (ExplicitlyForbiddenCoreTypes.Contains(fullName))
            {
                errors.Add($"Referenced type '{fullName}' is forbidden in behavior scripts.");
                continue;
            }

            if (IsCoreBclAssembly(asmName) && !IsCoreBclTypeAllowed(fullName))
            {
                errors.Add($"Referenced type '{fullName}' from '{asmName}' is not in the admitted core BCL allowlist.");
            }
        }

        foreach (var handle in reader.MemberReferences)
        {
            var memberRef = reader.GetMemberReference(handle);
            var memberName = reader.GetString(memberRef.Name);
            if (memberRef.Parent.Kind == HandleKind.TypeReference)
            {
                var (parentAsmName, parentFullName) = ResolveTypeReference(reader, (TypeReferenceHandle)memberRef.Parent);
                if (ExplicitlyForbiddenCoreTypes.Contains(parentFullName))
                {
                    errors.Add($"Referenced member '{parentFullName}.{memberName}' is forbidden in behavior scripts.");
                    continue;
                }

                if (IsCoreBclAssembly(parentAsmName) && !IsCoreBclMemberAllowed(parentFullName, memberName))
                {
                    errors.Add($"Referenced member '{parentFullName}.{memberName}' from '{parentAsmName}' is not in the admitted core BCL allowlist.");
                }
            }
        }

        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || !method.GetImport().Name.IsNil)
            {
                errors.Add($"P/Invoke '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
            }

            if ((method.ImplAttributes & MethodImplAttributes.InternalCall) != 0)
            {
                errors.Add($"InternalCall method '{reader.GetString(method.Name)}' is restricted in behavior scripts.");
            }
        }

        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if ((type.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout
                && !IsCompilerPrivateSizedBlob(reader, type))
            {
                errors.Add($"Explicit struct layout '{reader.GetString(type.Name)}' is restricted in behavior scripts.");
            }
        }
    }

    private static (string? AssemblyName, string FullTypeName) ResolveTypeReference(MetadataReader reader, TypeReferenceHandle handle)
    {
        var typeRef = reader.GetTypeReference(handle);
        var name = reader.GetString(typeRef.Name);
        var ns = reader.GetString(typeRef.Namespace);
        var scope = typeRef.ResolutionScope;

        if (scope.Kind == HandleKind.TypeReference)
        {
            var nestedParts = new Stack<string>();
            nestedParts.Push(name);
            var currentScope = scope;
            var depth = 0;
            while (currentScope.Kind == HandleKind.TypeReference && depth < 16)
            {
                depth++;
                var outerRef = reader.GetTypeReference((TypeReferenceHandle)currentScope);
                var outerName = reader.GetString(outerRef.Name);
                var outerNs = reader.GetString(outerRef.Namespace);
                currentScope = outerRef.ResolutionScope;
                if (currentScope.Kind != HandleKind.TypeReference)
                {
                    nestedParts.Push(FormatTypeName(outerNs, outerName));
                }
                else
                {
                    nestedParts.Push(outerName);
                }
            }

            var rootAsmName = currentScope.Kind == HandleKind.AssemblyReference
                ? reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)currentScope).Name)
                : null;
            return (rootAsmName, string.Join('+', nestedParts));
        }

        var asmName = scope.Kind == HandleKind.AssemblyReference
            ? reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name)
            : null;
        return (asmName, FormatTypeName(ns, name));
    }

    private static string FormatTypeName(string ns, string name)
        => string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";

    private static string? GetAttributeTypeFullName(MetadataReader reader, CustomAttribute attr)
    {
        if (attr.Constructor.Kind == HandleKind.MemberReference)
        {
            var memberRef = reader.GetMemberReference((MemberReferenceHandle)attr.Constructor);
            if (memberRef.Parent.Kind == HandleKind.TypeReference)
            {
                var typeRef = reader.GetTypeReference((TypeReferenceHandle)memberRef.Parent);
                return FormatTypeName(reader.GetString(typeRef.Namespace), reader.GetString(typeRef.Name));
            }
        }

        return null;
    }

    private static bool IsCompilerPrivateSizedBlob(MetadataReader metadata, TypeDefinition type)
    {
        if (type.GetDeclaringType().IsNil || type.GetFields().Count > 0)
        {
            return false;
        }

        var owner = metadata.GetTypeDefinition(type.GetDeclaringType());
        return owner.GetDeclaringType().IsNil
            && owner.Namespace.IsNil
            && string.Equals(metadata.GetString(owner.Name), "<PrivateImplementationDetails>", StringComparison.Ordinal);
    }
}
