using Microsoft.Agents.AI.Workflows;

namespace IntoChat.OS.Kernel.DevUI;

internal static class ApprovalDemoWorkflow
{
    public const string Name = "approval-demo";

    public static Workflow Build()
    {
        var shout = ((Func<string, string>)(static text => text.ToUpperInvariant())).BindAsExecutor("shout");
        var approval = RequestPort.Create<string, bool>("approval");
        var finish = ((Func<bool, string>)(static approved => approved ? "written" : "declined")).BindAsExecutor("finish");
        return new WorkflowBuilder(shout).WithName(Name).AddEdge(shout, approval).AddEdge(approval, finish).WithOutputFrom(finish).Build();
    }
}
