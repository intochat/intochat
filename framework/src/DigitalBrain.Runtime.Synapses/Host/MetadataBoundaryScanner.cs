using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace DigitalBrain.Runtime.Synapses;

internal static class MetadataBoundaryScanner
{
    private const string Helpers = "<PrivateImplementationDetails>";

    private static readonly Dictionary<short, OperandType> Operands = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value, code => code.OperandType);

    public static bool IsCapabilityIn(Assembly[] loaded, MetadataReader metadata, TypeReferenceHandle handle)
    {
        var reference = metadata.GetTypeReference(handle);
        if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference)
        {
            return false;
        }

        var assemblyName = metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope).Name);
        var ns = metadata.GetString(reference.Namespace);
        var fullName = ns.Length == 0 ? metadata.GetString(reference.Name) : ns + "." + metadata.GetString(reference.Name);
        return IsCapabilityNamed(loaded, assemblyName, fullName);
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Capability interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static bool IsCapabilityNamed(Assembly[] loaded, string assemblyName, string fullName)
    {
        var type = loaded
            .Where(a => string.Equals(a.GetName().Name, assemblyName, StringComparison.Ordinal))
            .Select(a => a.GetType(fullName, throwOnError: false))
            .FirstOrDefault(t => t is not null);
        return type is { IsInterface: true } && type.IsDefined(typeof(CapabilityAttribute), inherit: false);
    }

    public static bool IsSizedBlob(MetadataReader metadata, TypeDefinition type)
    {
        if (type.GetDeclaringType().IsNil || type.GetFields().Count > 0)
        {
            return false;
        }

        var owner = metadata.GetTypeDefinition(type.GetDeclaringType());
        return owner.GetDeclaringType().IsNil && owner.Namespace.IsNil && metadata.GetString(owner.Name) == Helpers;
    }

    public static IEnumerable<string> CompilerOnlyCallsOutsideHelpers(PEReader pe, MetadataReader metadata)
    {
        foreach (var typeHandle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(typeHandle);
            var helpers = type.GetDeclaringType().IsNil && type.Namespace.IsNil && metadata.GetString(type.Name) == Helpers;
            if (helpers)
            {
                if (!IsCompilerGenerated(metadata, type))
                {
                    yield return Helpers + " not emitted by the compiler";
                }
                continue;
            }

            foreach (var violation in ScanTypeMethods(pe, metadata, type))
            {
                yield return violation;
            }
        }
    }

    private static IEnumerable<string> ScanTypeMethods(PEReader pe, MetadataReader metadata, TypeDefinition type)
    {
        var stateMachine = IsStateMachine(metadata, type);
        foreach (var methodHandle in type.GetMethods())
        {
            var method = metadata.GetMethodDefinition(methodHandle);
            if (method.RelativeVirtualAddress == 0)
            {
                continue;
            }

            foreach (var token in MethodTokens(pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader()))
            {
                if (CompilerOnlyName(metadata, token, stateMachine) is { } name)
                {
                    yield return $"{name} called from {metadata.GetString(type.Name)}.{metadata.GetString(method.Name)}";
                }
            }
        }
    }

    private static bool IsCompilerGenerated(MetadataReader metadata, TypeDefinition type) =>
        type.GetCustomAttributes().Select(metadata.GetCustomAttribute).Any(attribute =>
            attribute.Constructor.Kind == HandleKind.MemberReference
            && metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
            && MetadataSignatureNames.TypeName(metadata, (TypeReferenceHandle)parent).Type == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

    private static bool IsStateMachine(MetadataReader metadata, TypeDefinition type)
    {
        var name = metadata.GetString(type.Name);
        return !type.GetDeclaringType().IsNil && name.StartsWith('<') && name.Contains(">d__", StringComparison.Ordinal)
            && type.GetInterfaceImplementations().Select(i => metadata.GetInterfaceImplementation(i).Interface)
                .Any(i => i.Kind == HandleKind.TypeReference && MetadataSignatureNames.TypeName(metadata, (TypeReferenceHandle)i).Type == "System.Runtime.CompilerServices.IAsyncStateMachine");
    }

    private static string? CompilerOnlyName(MetadataReader metadata, EntityHandle token, bool inStateMachine)
    {
        if (token.Kind == HandleKind.MethodSpecification)
        {
            token = metadata.GetMethodSpecification((MethodSpecificationHandle)token).Method;
        }

        if (token.Kind != HandleKind.MemberReference)
        {
            return null;
        }

        var reference = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (Parent(metadata, reference.Parent) is not { } parent)
        {
            return null;
        }

        var name = parent.Type + "." + metadata.GetString(reference.Name);
        return AllowedApiMembers.CompilerOnly.Contains(name) || (!inStateMachine && AllowedApiMembers.StateMachineOnly.Contains(name))
            ? name
            : null;
    }

    private static List<EntityHandle> MethodTokens(BlobReader il)
    {
        var tokens = new List<EntityHandle>();
        while (il.RemainingBytes > 0)
        {
            var opcode = ReadOpcode(ref il);
            if (Operands.TryGetValue(opcode, out var operand) && operand is OperandType.InlineMethod or OperandType.InlineTok)
            {
                tokens.Add(MetadataTokens.EntityHandle(il.ReadInt32()));
            }
            else
            {
                SkipOperand(ref il, operand);
            }
        }

        return tokens;
    }

    private static short ReadOpcode(ref BlobReader il)
    {
        short value = il.ReadByte();
        return value == 0xFE ? unchecked((short)(0xFE00 | il.ReadByte())) : value;
    }

    private static void SkipOperand(ref BlobReader il, OperandType operand)
    {
        il.Offset += operand switch
        {
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + (4 * il.ReadInt32()),
            OperandType.InlineNone => 0,
            _ => 4,
        };
    }

    public static (string Namespace, string Type, TypeReferenceHandle Handle)? Parent(MetadataReader metadata, EntityHandle parent)
    {
        switch (parent.Kind)
        {
            case HandleKind.TypeReference:
                return WithHandle(metadata, (TypeReferenceHandle)parent);
            case HandleKind.TypeSpecification:
                var blob = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
                if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                {
                    return null;
                }

                _ = blob.ReadSignatureTypeCode();
                var open = blob.ReadTypeHandle();
                return open.Kind == HandleKind.TypeReference ? WithHandle(metadata, (TypeReferenceHandle)open) : null;
            default:
                return null;
        }
    }

    private static (string Namespace, string Type, TypeReferenceHandle Handle) WithHandle(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var (ns, type) = MetadataSignatureNames.TypeName(metadata, handle);
        return (ns, type, handle);
    }
}
