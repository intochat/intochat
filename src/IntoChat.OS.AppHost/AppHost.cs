using IntoChat.OS.AppHost;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

// Pick a predefined AIProfile: AIProfile.Local | AIProfile.Cloud | AIProfile.Hybrid (composable via + and .With(...))
var os = builder.AddIntoChatOS("os", AIProfile.Cloud)
    .WithVectorDb()
    .WithLiveKit();

var kernel = builder.AddDotnetProject("kernel", "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj")
    .WithReference(os);

builder.WithLiveKitWorker(kernel);

builder.Build().Run();
