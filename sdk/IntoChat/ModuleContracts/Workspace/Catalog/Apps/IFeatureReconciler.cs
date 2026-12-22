namespace IntoChat.Modules.Apps;

[IntoChat.Contracts.NeuronAlias("apps.reconciler"), IntoChat.Contracts.DefaultNeuronType("apps.reconciler")]
public interface IFeatureReconciler
{
    Task Reconcile(CancellationToken ct = default);

    static string Key(string brainId) => $"{brainId}/apps-reconciler";
}
