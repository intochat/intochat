using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Contracts;

namespace IntoChat;

public interface ILogic<TSignal> where TSignal : class
{
    Verdict Validate(TSignal signal);
}

[GenerateSerializer, Alias("brain.verdict")]
public sealed record Verdict([property: Id(0)] bool Allowed, [property: Id(1)] string Reason)
{
    [Id(2)] public string Rule { get; init; } = "";

    public static Verdict Allow() => new(true, "");
    public static Verdict Reject(string reason) => new(false, reason);
}

public static class NeuronAliases
{
    public static string? Of(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        for (var current = type; current is not null; current = current.BaseType)
        {
            var alias = current.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
                ?? current.GetCustomAttribute<AliasAttribute>(inherit: false)?.Alias;
            if (alias is not null)
            {
                return alias;
            }
        }

        return null;
    }
}

public static class NeuronKeys
{
    public static string FullKey(this NeuronId id) => $"{id.Brain.Value}/{id.Key}";

    public static string SystemShard(string key)
        => "system-" + (SHA256.HashData(Encoding.UTF8.GetBytes(key))[0] & 0x0F).ToString("X2");
}
