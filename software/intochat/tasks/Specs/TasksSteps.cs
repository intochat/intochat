using TaskStatus = IntoChat.Software.Tasks.Contracts.TaskStatus;
using IntoChat.Software.Tasks.Contracts;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Software.Tasks.Internal;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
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
    private FakeOrchestrator? _orchestrator;
    private long _tasksCreatedCount;
    private MeterListener? _meterListener;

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

    [When(@"the owner adds task ""(.*)"" with tag ""(.*)"", switches to ""(.*)"", opens its drawer, and clicks ""Delegate to Assistant""")]
    public async Task WhenOwnerAddsTaskSwitchesToKanbanAndDelegates(string title, string tag, string viewMode)
    {
        _tasksCreatedCount = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.tasks.created")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.tasks.created")
            {
                Interlocked.Add(ref _tasksCreatedCount, measurement);
            }
        });
        _meterListener.Start();

        _orchestrator = new FakeOrchestrator();
        _harness = await SoftwareTestHarness<TasksSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<IOrchestrator>(_orchestrator));

        var screen = (TasksScreen)_harness.Get<ITasksScreen>("default");
        await screen.Open();
        await screen.On(new TasksAddTask(title, tag));
        await screen.On(new TasksSetViewMode(viewMode));
        var json = ViewValidation.Serialize(screen.Render());
        Assert.Contains("drawer:task-detail", json, StringComparison.Ordinal);
        Assert.Contains("Kanban Board", json, StringComparison.Ordinal);
        await screen.On(new TasksDelegateToAssistant());
    }

    [Then(@"IOrchestrator receives a work item for ""(.*)""")]
    public void ThenOrchestratorReceivesWorkItem(string expectedGoal)
    {
        Assert.NotNull(_orchestrator);
        Assert.Contains(_orchestrator!.SpawnedGoals, g => g.Contains(expectedGoal, StringComparison.Ordinal));
        Assert.True(Interlocked.Read(ref _tasksCreatedCount) >= 1, "Expected intochat.tasks.created >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    private sealed class FakeOrchestrator : IOrchestrator
    {
        public ConcurrentQueue<string> SpawnedGoals { get; } = new();

        public Task<OrchestrationRunDto> Spawn(OrchestrationSpawnRequest request, CancellationToken ct = default)
        {
            SpawnedGoals.Enqueue(request.Goal);
            var now = TimeProvider.System.GetUtcNow();
            return Task.FromResult(new OrchestrationRunDto(
                $"run-{SpawnedGoals.Count}",
                request.Goal,
                "Running",
                request.DelegationTier,
                request.ParentRunId,
                null,
                now,
                now,
                []));
        }

        public Task<OrchestrationRunDto?> Get(string runId, CancellationToken ct = default) => Task.FromResult<OrchestrationRunDto?>(null);
        public Task<OrchestrationRunDto[]> Active(CancellationToken ct = default) => Task.FromResult<OrchestrationRunDto[]>([]);
        public Task<OrchestrationRunDto?> Steer(string runId, OrchestrationSteerRequest request, CancellationToken ct = default) => Task.FromResult<OrchestrationRunDto?>(null);
        public Task ReportState(OrchestrationRunDto snapshot, CancellationToken ct = default) => Task.CompletedTask;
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
