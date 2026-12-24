using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Modules.Invites.Contracts;

namespace IntoChat.Modules.Identity.Codes;

[NeuronAlias("circles.invite-key"), DefaultNeuronType("circles.invite-key"), Internal]
internal interface ICodeKey
{
    const string Type = "circles.invite-key";
    const string Key = "system/main";
    const string Configuration = "IntoChatOS:Circles:InviteHmacKey";

    Task<byte[]> Get();
}

[NeuronAlias("circles.invite-code"), DefaultNeuronType("circles.invite-code"), Internal]
internal interface ICodeIndex
{
    const string Type = "circles.invite-code";

    Task Bind(CodePurpose purpose, string brain, string reference, DateTimeOffset expiresAt);
    Task<CodeTarget?> Resolve(CodePurpose purpose);
    Task<CodeTarget?> Lookup(CodePurpose purpose);
    Task Spend();

    static string Key(string codeHash) => $"system/{codeHash}";
}

internal static class CodeContractCatalogInitializer
{
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Register()
        => ContractCatalog.Register(
            ContractCatalog.Describe(typeof(ICodeKey)),
            ContractCatalog.Describe(typeof(ICodeIndex)));
#pragma warning restore CA2255
}
