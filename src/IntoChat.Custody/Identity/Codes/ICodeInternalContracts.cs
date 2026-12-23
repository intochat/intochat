using DigitalBrain;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Modules.Invites.Contracts;

namespace IntoChat.Modules.Identity.Codes;

[NeuronAlias("circles.invite-key"), DefaultNeuronType("circles.invite-key"), Internal]
[IntoChat.Brains.GuestDenied]
internal interface ICodeKey
{
    const string Type = "circles.invite-key";
    const string Key = "system/main";
    const string Configuration = "IntoChatOS:Circles:InviteHmacKey";

    Task<byte[]> Get();
}

[NeuronAlias("circles.invite-code"), DefaultNeuronType("circles.invite-code"), Internal]
[IntoChat.Brains.GuestDenied]
internal interface ICodeIndex
{
    const string Type = "circles.invite-code";

    Task Bind(CodePurpose purpose, string brain, string reference, DateTimeOffset expiresAt);
    Task<CodeTarget?> Resolve(CodePurpose purpose);
    Task<CodeTarget?> Lookup(CodePurpose purpose);
    Task Spend();

    static string Key(string codeHash) => $"system/{codeHash}";
}
