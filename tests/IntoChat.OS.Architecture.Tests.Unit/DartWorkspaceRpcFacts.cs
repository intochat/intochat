using System.Reflection;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Identity.Contracts;
using static IntoChat.OS.Architecture.Tests.Unit.NodeSchema;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The typed Dart RPC facade the workspace clients call: one typed sender per method of the headless catalog contracts
// (IChatWorkspace, IFriends, IProfile, IFilesBrowser, IPosts), emitted from their C# interfaces into
// ui/lib/src/generated/workspace_rpc.dart. The contract alias, key, method name and argument order come from the
// contract attributes and signatures, so a client never hardcodes a contract string or argument list. The generated
// file is checked in and verified against the C# shape by the fact below.
public sealed partial class DartWorkspaceRpcFacts
{
    private static readonly string Target = Repository.UiGenerated("workspace_rpc.dart");

    // The workspace RPC contracts and the default key each neuron family addresses them by.
    private static readonly (Type Interface, string ClassName, string Contract, string Key)[] Contracts =
    [
        (typeof(IChatWorkspace), "ChatWorkspaceRpc", ChatWorkspaceDefaults.TypeName, ChatWorkspaceDefaults.DefaultKey),
        (typeof(IFriends), "FriendsRpc", "friends", FriendsDefaults.KeyPart),
        (typeof(IProfile), "ProfileRpc", "os.profile", "profile"),
        (typeof(IFilesBrowser), "FilesBrowserRpc", FilesBrowserDefaults.TypeName, FilesBrowserDefaults.DefaultKey),
        (typeof(IPosts), "PostsRpc", "social.posts", IPosts.DefaultKey),
        (typeof(ICodebaseSession), "CodebaseSessionRpc", "codebase.session", ICodebaseSession.DefaultKey),
    ];

    [Fact]
    public void TheDartWorkspaceRpcClientsAreGeneratedFromTheCsharpContracts()
        => AssertGeneratedMatchesOnDisk(Target, Generate());

    internal static string Generate()
    {
        var dart = new StringBuilder();
        dart.Append("// This is a generated file - do not edit.\n//\n// Generated from the workspace Contracts by DartWorkspaceRpcFacts (IntoChat.OS.Architecture.Tests.Unit).\n\n");
        dart.Append("typedef NeuronCaller = Future<Map<String, dynamic>?> Function(\n  String contract,\n  String key,\n  String method,\n  List<Object?> arguments,\n);\n\n");
        foreach (var (contractInterface, className, contract, key) in Contracts)
        {
            dart.Append($"/// Typed RPC senders for `{contract}` at key `{key}`.\n");
            dart.Append($"final class {className} {{\n");
            dart.Append($"  const {className}(this.callNeuron);\n\n");
            dart.Append("  final NeuronCaller callNeuron;\n\n");
            dart.Append($"  static const String contract = '{contract}';\n");
            dart.Append($"  static const String key = '{key}';\n\n");
            foreach (var method in contractInterface.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(static m => !m.IsStatic && !m.IsSpecialName))
            {
                dart.Append(Method(method));
            }
            dart.Append("}\n\n");
        }
        return dart.ToString();
    }

    private static string Method(MethodInfo method)
    {
        var parameters = method.GetParameters().Where(parameter => parameter.ParameterType != typeof(CancellationToken)).ToArray();
        var required = new List<string>();
        var optional = new List<string>();
        var arguments = new List<string>();
        foreach (var parameter in parameters)
        {
            var name = DartIdentifier(parameter.Name!);
            var referenceNullable = new NullabilityInfoContext().Create(parameter).ReadState == NullabilityState.Nullable;
            var type = DartType(parameter.ParameterType, referenceNullable);
            if (parameter.HasDefaultValue)
            {
                // A nullable optional parameter defaults to null in Dart with no initializer; any other default is written out.
                optional.Add(parameter.DefaultValue is null && type.EndsWith('?')
                    ? $"{type} {name}"
                    : $"{type} {name} = {DefaultValue(parameter.DefaultValue)}");
            }
            else
            {
                required.Add($"{type} {name}");
            }
            arguments.Add(name);
        }
        var signature = new StringBuilder();
        signature.Append(string.Join(", ", required));
        if (optional.Count > 0)
        {
            signature.Append(required.Count > 0 ? ", {" : "{");
            signature.Append(string.Join(", ", optional));
            signature.Append('}');
        }
        var sender = $"callNeuron(contract, key, '{method.Name}', [{string.Join(", ", arguments)}])";
        return parameters.Length == 0
            ? $"  Future<Map<String, dynamic>?> {DartIdentifier(method.Name)}() => {sender};\n\n"
            : $"  Future<Map<String, dynamic>?> {DartIdentifier(method.Name)}({signature}) =>\n      {sender};\n\n";
    }

    private static string DartIdentifier(string name)
    {
        var camel = char.ToLowerInvariant(name[0]) + name[1..];
        return camel is "default" or "switch" or "enum" or "class" ? camel + "Value" : camel;
    }

    // Wrapper identity structs travel as their string value on the wire; array elements become Dart lists.
    private static string DartType(Type type, bool referenceNullable)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        var nullable = underlying is not null || referenceNullable;
        var bare = underlying ?? type;
        if (DartModelWriter.ElementOf(bare) is { } element)
        {
            return $"List<{DartType(element, referenceNullable: false)}>" + (nullable ? "?" : "");
        }
        return DartScalar(bare) + (nullable ? "?" : "");
    }

    private static string DartScalar(Type type)
    {
        if (type == typeof(string) || type == typeof(AccountId) || type == typeof(BrainId) || type == typeof(ModelId) || type == typeof(Code)) { return "String"; }
        if (type == typeof(int) || type == typeof(long)) { return "int"; }
        if (type == typeof(double) || type == typeof(decimal)) { return "double"; }
        if (type == typeof(bool)) { return "bool"; }
        // Enums travel by number; records and other objects travel as their wire JSON and are passed through unchanged.
        return type.IsEnum ? "int" : "Object";
    }

    private static string DefaultValue(object? value)
    {
        if (value is null) { return "null"; }
        return value switch
        {
            bool flag => flag ? "true" : "false",
            int number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            long number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            double number => number.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture),
            string text => "'" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "'",
            _ when value.GetType().IsEnum => Convert.ToInt64(value).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new NotSupportedException($"No Dart default for {value.GetType()}."),
        };
    }
}
