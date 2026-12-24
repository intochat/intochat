#:project ../../sdk/IntoChat.Client/IntoChat.Client.csproj
#:project ../../software/IntoChat.Software.csproj
#:property PublishAot=false
using IntoChat.Client;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.Apps.Tasks;
using TaskStatus = IntoChat.Modules.Apps.Tasks.TaskStatus;

// When a task whose title mentions "poem" is created, an agent writes a short poem and this script saves it as a text file.
using var brain = new Brain("poems");
var folder = Directory.CreateDirectory(args.FirstOrDefault() ?? "poems").FullName;
var tasks = brain.Get<ITasks>();

await foreach (var e in brain.On<TasksChanged>())
{
    if (e.Signal.Status != TaskStatus.Queued) { continue; }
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
