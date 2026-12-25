using IntoChat.Apps.Tasks;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Tasks.Tests.Unit;

public sealed class TasksPackageFacts
{
    [Fact]
    public void TasksAppRendersDefaultBoard()
    {
        var app = new TasksApp(NullLogger<TasksApp>.Instance);
        var view = app.Render();

        Assert.NotNull(view);
        Assert.Equal("tasks", TasksPackage.SoftwareId.Name);
        Assert.Equal("intochat", TasksPackage.SoftwareId.Owner);
    }
}
