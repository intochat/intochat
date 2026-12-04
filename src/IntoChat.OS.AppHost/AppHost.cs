using IntoChat.OS.AppHost;
using IntoChat.OS.Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddIntoChatOSPipelines();

// Pick a predefined profile: UseLocalProfile() | UseCloudProfile() | UseHybridProfile()
builder.AddIntoChatOS("Modules")
    .UseHybridProfile()
    // .UseLocalProfile()
    // .UseCloudProfile()
    .AddKernel("../IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj");

builder.AddQdrant();
builder.AddLiveKit();

builder.Build().Run();
