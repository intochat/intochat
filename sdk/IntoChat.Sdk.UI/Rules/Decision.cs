using IntoChat.Sdk.UI.Synapses;
using IntoChat;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using IntoChat.Rules;

namespace IntoChat.Sdk.UI.Rules;

public sealed record PredicateRule<TValue>(
    string Name,
    TValue Value,
    Func<TValue, string?> EvaluateRefusal) : Rule(Name)
{
    public override bool Broken => EvaluateRefusal(Value) is not null;
    public override string Message => EvaluateRefusal(Value) ?? string.Empty;
    public override string ToString() => Broken ? $"{Name}: broken ({Message})" : $"{Name}: ok";
}

public sealed record DecisionRefusal(Rejected Rejection);

public sealed record Decision<TState> where TState : class
{
    private readonly TState? _next;
    private readonly IReadOnlyList<Signal> _events;
    private readonly Rejected? _rejection;

    private Decision(TState next, IReadOnlyList<Signal> events)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(events);
        _next = next;
        _events = events;
        _rejection = null;
        IsAccepted = true;
    }

    private Decision(Rejected rejection)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        _next = null;
        _events = [];
        _rejection = rejection;
        IsAccepted = false;
    }

    [MemberNotNullWhen(true, nameof(Next))]
    [MemberNotNullWhen(false, nameof(Rejection))]
    public bool IsAccepted { get; }

    [MemberNotNullWhen(true, nameof(Rejection))]
    [MemberNotNullWhen(false, nameof(Next))]
    public bool IsRefused => !IsAccepted;

    public TState? Next => _next;
    public IReadOnlyList<Signal> Events => _events;
    public Rejected? Rejection => _rejection;

    public static Decision<TState> Accepted(TState next, IReadOnlyList<Signal>? events = null) => new(next, events ?? []);
    public static Decision<TState> Refused(Rejected rejection) => new(rejection);

    public TResult Match<TResult>(Func<TState, IReadOnlyList<Signal>, TResult> onAccepted, Func<Rejected, TResult> onRefused)
    {
        ArgumentNullException.ThrowIfNull(onAccepted);
        ArgumentNullException.ThrowIfNull(onRefused);
        return IsAccepted ? onAccepted(Next, _events) : onRefused(Rejection);
    }

    public static implicit operator Decision<TState>(TState next)
    {
        return new(next, []);
    }

    [return: NotNullIfNotNull(nameof(refusal))]
    public static implicit operator Decision<TState>?(DecisionRefusal? refusal)
    {
        return refusal is null ? null : new Decision<TState>(refusal.Rejection);
    }
}

public static class Decision
{
    public static Rule Rule<TValue>(string name, TValue value, Func<TValue, bool> broken, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(broken);
        ArgumentNullException.ThrowIfNull(message);
        return new PredicateRule<TValue>(name, value, v => broken(v) ? message : null);
    }

    public static Rule Rule<TValue>(string name, TValue value, Func<TValue, bool> broken, Func<TValue, string> message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(broken);
        ArgumentNullException.ThrowIfNull(message);
        return new PredicateRule<TValue>(name, value, v => broken(v) ? message(v) : null);
    }

    public static Rule Require<TValue>(string name, TValue value, Func<TValue, bool> valid, string message)
    {
        ArgumentNullException.ThrowIfNull(valid);
        return Rule(name, value, v => !valid(v), message);
    }

    public static Rule Require<TValue>(string name, TValue value, Func<TValue, bool> valid, Func<TValue, string> message)
    {
        ArgumentNullException.ThrowIfNull(valid);
        return Rule(name, value, v => !valid(v), message);
    }

    public static Decision<TState> Accept<TState>(TState next, params Signal[] events) where TState : class
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(events);
        return Decision<TState>.Accepted(next, events);
    }

    public static Decision<TState> Refuse<TState>(Rejected rejection) where TState : class
        => Decision<TState>.Refused(rejection);

    public static DecisionRefusal? Check(string operation, params Rule[] rules)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(rules);
        var rejected = IntoChat.Rules.Rules.Judge(operation, rules);
        return rejected is null ? null : new DecisionRefusal(rejected);
    }

    public static DecisionRefusal? Check(
        Rule first,
        Rule? second = null,
        Rule? third = null,
        [CallerMemberName] string operation = "command")
    {
        ArgumentNullException.ThrowIfNull(first);
        var op = NormalizeOperationName(operation);
        ReadOnlySpan<Rule> span = second is null ? [first] : third is null ? [first, second] : [first, second, third];
        var rejected = IntoChat.Rules.Rules.Judge(op, span);
        return rejected is null ? null : new DecisionRefusal(rejected);
    }

    internal static string NormalizeOperationName(string memberName)
    {
        if (string.IsNullOrWhiteSpace(memberName)) { return "command"; }
        Span<char> buffer = stackalloc char[memberName.Length * 2];
        var pos = 0;
        for (var i = 0; i < memberName.Length; i++)
        {
            var ch = memberName[i];
            if (char.IsUpper(ch))
            {
                if (i > 0 && !char.IsUpper(memberName[i - 1]) && memberName[i - 1] is not ('-' or '_')) { buffer[pos++] = '-'; }
                buffer[pos++] = char.ToLowerInvariant(ch);
            }
            else
            {
                buffer[pos++] = ch;
            }
        }
        return new string(buffer[..pos]);
    }
}
