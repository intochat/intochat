using IntoChat.OS.AppHost;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

var qdrant = builder.AddQdrant("qdrant");
var livekit = builder.AddLiveKit("livekit");

var os = builder.AddIntoChatOS("os", AIProfile.Cloud);

var kernel = builder.AddIntoChatKernel(os, "../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj")
    .WithReference(qdrant).WaitFor(qdrant)
    .WithReference(livekit).WaitFor(livekit);

builder.AddIntoChatGateway(os, kernel);

builder.Build().Run();
