using TaskStatus = IntoChat.Software.Tasks.Contracts.TaskStatus;
using IntoChat.Software.Tasks.Contracts;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage;
using IntoChat.Testing;
using Orleans.Runtime;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Tasks.Specs;

[Binding]
public sealed class TasksSteps : IAsyncDisposable
{
    private SoftwareTestHarness<TasksSoftware>? _harness;
    private string _brain = "alice";
    private string? _taskId;
    private UnauthorizedAccessException? _lastException;

    private ITasks Board => _harness!.Get<ITasks>(ITasks.DefaultKey);

    [When(@"""(.*)"" creates task ""(.*)"" and transitions it to InProgress")]
    public async Task WhenCreatesAndTransitions(string user, string title)
    {
        _brain = user;
        _harness = await SoftwareTestHarness<TasksSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user);

        using (EnterPersonCaller(user))
        {
            var created = await Board.CreateAsync(title);
            _taskId = created.TaskId;
            await Board.TransitionAsync(_taskId, TaskStatus.InProgress);
        }
    }

    [When(@"agent ""(.*)"" posts an AskPrompt ""(.*)"" with options ""(.*)""")]
    public async Task WhenAgentPostsAskPrompt(string agent, string question, string optionsCsv)
    {
        var options = optionsCsv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        using (EnterAgentCaller(agent))
        {
            await Board.AskAsync(_taskId!, new TaskAskPrompt(question, options, RecommendedIndex: 0));
        }
    }

    [When(@"agent ""(.*)"" attempts to call AnswerAskAsync directly")]
    public async Task WhenAgentAttemptsAnswerAsk(string agent)
    {
        _lastException = null;
        using (EnterAgentCaller(agent))
        {
            try
            {
                await Board.AnswerAskAsync(_taskId!, "Yes");
            }
            catch (UnauthorizedAccessException ex)
            {
                _lastException = ex;
            }
        }
    }

    [Then(@"AnswerAskAsync is rejected as PersonOnly")]
    public void ThenRejectedAsPersonOnly()
    {
        Assert.NotNull(_lastException);
        Assert.IsType<UnauthorizedAccessException>(_lastException);
    }

    [When(@"""(.*)"" answers ""(.*)"", attaches StorageRef ""(.*)"", and the TaskLedger neuron deactivates and reactivates")]
    public async Task WhenAnswersAttachesAndDeactivates(string user, string answer, string storageUri)
    {
        using (EnterPersonCaller(user))
        {
            await Board.AnswerAskAsync(_taskId!, answer);
            await Board.AttachArtifactAsync(_taskId!, new StorageRef(new StorageUri(storageUri), MediaType: "text/plain"));
        }

        await _harness!.DeactivateGrainAsync<ITasks>();
    }

    [Then(@"task ""(.*)"" retains answer ""(.*)"" and its StorageRef artifact")]
    public async Task ThenRetainsAnswerAndArtifact(string title, string expectedAnswer)
    {
        var loaded = await Board.ReadAsync(_taskId!);
        Assert.NotNull(loaded);
        Assert.Equal(title, loaded!.Title);
        Assert.NotNull(loaded.LastAnswer);
        Assert.Equal(expectedAnswer, loaded.LastAnswer!.SelectedOption);
        Assert.Contains(loaded.Artifacts, a => a.Uri.Value == "storage://local/logs/build.txt");
    }

    private IDisposable EnterPersonCaller(string handle)
        => EnterRequestContextCaller($"person:{_brain}:{handle}");

    private IDisposable EnterAgentCaller(string agentName)
        => EnterRequestContextCaller($"agent:{_brain}:{agentName}");

    private static IDisposable EnterRequestContextCaller(string encoded)
    {
        var previous = RequestContext.Get("db.test.caller");
        RequestContext.Set("db.test.caller", encoded);
        return new RequestContextScope(previous);
    }

    private sealed class RequestContextScope(object? previous) : IDisposable
    {
        public void Dispose()
        {
            if (previous is null)
            {
                RequestContext.Remove("db.test.caller");
            }
            else
            {
                RequestContext.Set("db.test.caller", previous);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
