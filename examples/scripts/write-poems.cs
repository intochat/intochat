#:project ../../sdk/IntoChat.Client/IntoChat.Client.csproj
#:project ../../software/intochat/assistant/IntoChat.Assistant.Contracts/IntoChat.Assistant.Contracts.csproj
#:property PublishAot=false
using DigitalBrain;
using IntoChat.Client;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Agents;

// When a task whose title mentions "poem" is created, an agent writes a short poem and this script saves it as a text file.
using var brain = new Brain("poems");
var folder = Directory.CreateDirectory(args.FirstOrDefault() ?? "poems").FullName;
var tasks = brain.Get<ITasks>();

await foreach (var e in brain.On<TasksChanged>())
{
    if (e.Signal.Status != ScriptTaskStatus.Queued) { continue; }
    var task = await tasks.Read(e.Signal.TaskId);
    if (task is null || !task.Title.Contains("poem", StringComparison.OrdinalIgnoreCase)) { continue; }

    var file = Path.Combine(folder, $"{e.Id}.txt");
    if (File.Exists(file)) { continue; }                               // written before a crash: nothing left to do
    var poem = await brain.Get<IAgentAsk>($"poems-{e.Id}")             // the same key returns the same answer
        .Ask("You are a poet. Answer with four short lines.", task.Title);
    File.WriteAllText(file + ".tmp", poem);
    File.Move(file + ".tmp", file, overwrite: true);                   // the file appears whole or not at all
    Console.WriteLine($"{Path.GetFileName(file)}: {task.Title}");
}

internal enum ScriptTaskStatus { Queued, Running, Completed }

internal sealed record ScriptTaskItem(string TaskId, string Title, ScriptTaskStatus Status);

[IntoChat.Signal("tasks.changed")]
internal sealed record TasksChanged(string TaskId, ScriptTaskStatus Status) : Signal;

[NeuronAlias("tasks.board"), DefaultNeuronType("tasks.board"), DefaultNeuronKey("default")]
internal interface ITasks
{
    Task<ScriptTaskItem?> Read(string taskId, CancellationToken ct = default);
}
