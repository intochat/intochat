using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Skills;
using IntoChat.Software.Marketplace.Runtime.Workspace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Brain;
using IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Software.Marketplace.Runtime.Workspace.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Sharing;
using IntoChat.Software.Marketplace.Runtime.Workspace.Shell;
using IntoChat.Software.Marketplace.Runtime.Workspace.System;
using IntoChat.Software.UI.Runtime.Shell.Shell;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Sdk.Connectors.Http;

namespace IntoChat.Kernel;

internal static class SkillCliCommand
{
    public static Task<int> RunAsync(string[] skillArgs, CancellationToken ct)
        => SkillCliBootstrap.RunAsync(skillArgs, Console.Out, Console.Error, PostSkillRequestAsync, ct);

    private static async Task<(int StatusCode, string Body)> PostSkillRequestAsync(
        string endpoint,
        byte[] payloadUtf8,
        string? bearerToken,
        CancellationToken ct)
    {
        using var http = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new ByteArrayContent(payloadUtf8),
        };
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearerToken);
        }

        using var resp = await http.SendAsync(req, ct);
        return ((int)resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
    }
}
