using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Policies;

// Answers each call with the next queued reply; records the system prompt and the last user message of each call.
public sealed class FakePolicyModel(params string[] replies) : IPolicyModel
{
    private readonly Queue<string> _replies = new(replies);
    private readonly List<string> _prompts = [];
    private readonly List<string> _systems = [];

    public int Calls => _prompts.Count;

    public IReadOnlyList<string> Prompts => _prompts;

    public IReadOnlyList<string> Systems => _systems;

    public void Enqueue(params string[] next)
    {
        ArgumentNullException.ThrowIfNull(next);
        foreach (var reply in next)
        {
            _replies.Enqueue(reply);
        }
    }

    public Task<ModelDescriptor?> Describe(string brainId, CancellationToken ct) => Task.FromResult<ModelDescriptor?>(null);

    public Task<InferenceResult> Generate(string brainId, InferenceRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _systems.Add(TextOf(request.Messages.First(static message => message.Role == "system")));
        _prompts.Add(TextOf(request.Messages.Last(static message => message.Role == "user")));
        if (!_replies.TryDequeue(out var reply))
        {
            throw new InvalidOperationException("FakePolicyModel has no queued reply.");
        }

        return Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText(reply)])], "stop", null, null, "fake"));
    }

    private static string TextOf(AiMessage message) => string.Concat(message.Content.OfType<AiText>().Select(static text => text.Text));
}
