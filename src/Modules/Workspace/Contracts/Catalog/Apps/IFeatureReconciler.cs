namespace IntoChat.OS.Modules.Apps;

[IntoChat.OS.Contracts.NeuronAlias("apps.reconciler"), IntoChat.OS.Contracts.DefaultNeuronType("apps.reconciler")]
public interface IFeatureReconciler
{
    Task Reconcile(CancellationToken ct = default);

    static string Key(string brainId) => $"{brainId}/apps-reconciler";
}
