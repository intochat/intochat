using DigitalBrain;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Invites.Contracts;

public enum CodePurpose
{
    Legacy = 0,
    Friend = 1,
    Device = 2,
}

public sealed record CodeTarget(BrainId Brain, string Reference, DateTimeOffset ExpiresAt);

[Internal]
public interface ICodeBook
{
    Task<string> Bind(Code code, CodePurpose purpose, BrainId brain, string reference, DateTimeOffset expiresAt);
    Task<string> HashOf(Code code);
    Task<CodeTarget?> Find(CodePurpose purpose, string hash);
    Task<CodeTarget?> Lookup(CodePurpose purpose, string hash);
    Task Spend(string hash);
}