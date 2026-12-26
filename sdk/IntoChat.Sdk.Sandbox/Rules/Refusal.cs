using IntoChat.Rules;
namespace IntoChat.Sdk.Sandbox.Rules;

public abstract record Refusal(string Code)
{
    public abstract string Message { get; }

    public Rejected ToRejected(string operation) => new(operation, [Code], [Message]);
}
