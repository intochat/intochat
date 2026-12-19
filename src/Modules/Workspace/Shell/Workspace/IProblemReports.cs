using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Flutter.Workspace;

[NeuronAlias("ui.problem-reports"), DefaultNeuronType("ui.problem-reports")]
internal interface IProblemReports
{
    Task<ProblemReport> Add(string workspaceId, string intentId, string message);
    Task<IReadOnlyList<ProblemReport>> Read();
}
