using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// Stands in for the Host's confined runner in engineering facts: it records every spec it is handed and answers
// with what the script returns, so a fact can play a coder CLI or a dotnet build without starting one.
internal sealed class ScriptedConfinedRunner(Func<ConfinementSpec, CancellationToken, Task<ConfinedProcessResult>> script) : IConfinedProcessRunner
{
    public List<ConfinementSpec> Specs { get; } = [];

    public ScriptedConfinedRunner(string standardOutput = "", int exitCode = 0)
        : this((_, _) => Task.FromResult(Result(exitCode, standardOutput)))
    {
    }

    public static ConfinedProcessResult Result(int exitCode = 0, string standardOutput = "", string standardError = "", bool timedOut = false)
        => new(exitCode, standardOutput, standardError, timedOut, TimeSpan.FromMilliseconds(5), ConfinementMode.JobObject);

    public async Task<ConfinedProcessResult> RunAsync(ConfinementSpec spec, CancellationToken cancellationToken = default)
    {
        lock (Specs)
        {
            Specs.Add(spec);
        }

        return await script(spec, cancellationToken);
    }

    public ConfinedProcessSession StartSession(ConfinementSpec spec) => throw new NotSupportedException();
}
