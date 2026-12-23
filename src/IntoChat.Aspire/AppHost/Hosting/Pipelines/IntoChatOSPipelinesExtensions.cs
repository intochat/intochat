namespace IntoChat.Aspire.Hosting;

public static class IntoChatOSPipelinesExtensions
{
    public static IDistributedApplicationBuilder AddIntoChatOSPipelines(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddReleasePackagingPipeline();
        builder.AddLocalDevPipeline();
        builder.AddCandidateVerificationPipeline();
        builder.AddRollingKernelUpgradePipeline();
        return builder;
    }
}
