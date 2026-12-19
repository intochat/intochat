namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Contracts.NeuronAlias("apps.reconciler"), DigitalBrain.Contracts.DefaultNeuronType("apps.reconciler")]
public interface IFeatureReconciler
{
    Task Reconcile(CancellationToken ct = default);

    static string Key(string brainId) => $"{brainId}/apps-reconciler";
}
