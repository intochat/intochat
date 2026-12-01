using System.Net.Http.Json;
using DigitalBrain;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Tests.Browser.Scenarios;
using Microsoft.Playwright;

namespace IntoChat.OS.Tests.Browser.Scripts;

/// <summary>
/// Live browser E2E journeys proving Flutter UI interactions wake in-process debuggable <c>Brain</c> scripts over the real
/// gRPC loopback edge and visibly update IntoChat UI neurons in Chromium.
/// Run with <c>INTOCHAT_E2E_HEADED=1</c> to watch live; set <c>INTOCHAT_E2E_PAUSE=1</c> to pause for inspection.
/// </summary>
[Collection(nameof(ScriptBrowserJourneyCollection))]
public sealed class ScriptBrowserJourneys(ScriptBrowserJourneyFixture host)
{
    [Fact]
    public async Task ClickingButtonControlInFlutter_WakesPublisherFilteredScript_AndUpdatesTasksLiveInBrowser()
    {
        var ct = TestContext.Current.CancellationToken;
        const string scriptName = "button-e2e-bot";
        var marker = $"Script handled click {Guid.NewGuid().ToString("N")[..8]}";

        await host.ApproveAsync(
            scriptName,
            "script.cursor/{0}/" + scriptName,
            "control.button/{0}/*",
            "tasks/{0}/*");

        // Open the Gallery on the control.button page via its HTTP request route so the button control is mounted.
        var galleryId = new NeuronId(host.BrainId, "app.gallery", "default");
        var buttonId = new NeuronId(host.BrainId, "control.button", ScreenExtensions.ChildAddress(galleryId, "control.button"));
        using (var http = host.CreateKernelClient())
        {
            using var open = await http.PostAsJsonAsync(
                $"/brains/{host.Scope}/apps/gallery/request",
                new { operation = "open", input = """{"page":"control.button"}""" },
                ct);
            Assert.True(open.IsSuccessStatusCode, $"Failed to open Gallery control.button page: {(int)open.StatusCode}");
        }

        // Prime the script's publisher-filtered cursor at the brain's present before clicking so there is no startup race.
        using (var primer = host.CreateScript(scriptName))
        {
            await primer.Get<IScriptCursor>(scriptName).Open(["control.clicked"], buttonId.ToString());
        }

        // Start the in-process script listening ONLY to Clicked signals from Gallery's button control.
        var handled = new TaskCompletionSource<Clicked>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var running = host.RunScriptAsync(scriptName, async (brain, scriptCt) =>
        {
            // Setting an IDE breakpoint inside this loop stops right here while Chromium shows the live UI.
            await foreach (var clicked in brain.On<Clicked>(from: buttonId, ct: scriptCt))
            {
                await brain.Get<ITasks>().Create(marker);
                handled.TrySetResult(clicked.Signal);
                break;
            }
        }, ct);

        var (context, page) = await host.OpenPageAsync("apps/gallery/view", ct: ct);
        await using var browserContext = context;
        var buttonSlot = page.Locator("[flt-semantics-identifier=\"child:control.button\"]").First;
        await buttonSlot.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 60_000 }).WaitAsync(ct);

        var sendButton = buttonSlot.Locator("xpath=descendant-or-self::*[@role='button']").First;
        await host.OutlineAsync(page, sendButton);
        await sendButton.ClickAsync(new() { Timeout = 15_000 }).WaitAsync(ct);

        var signal = await handled.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.Equal("control.button", signal.Key);

        // Navigate Chromium to TasksApp and verify the task created by the script is visibly rendered.
        await page.GotoAsync(host.ShellFor("apps/tasks/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
        var hostSemantics = page.Locator("flt-semantics-host");
        await hostSemantics.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var visible = string.Empty;
        while (DateTimeOffset.UtcNow < deadline)
        {
            visible = await page.EvaluateAsync<string>(
                """
                () => {
                  const host = document.querySelector('flt-semantics-host');
                  if (!host) return '';
                  const labels = [];
                  host.querySelectorAll('*').forEach(e => {
                    const a = e.getAttribute('aria-label');
                    if (a) labels.push(a);
                  });
                  return (host.innerText || '') + '\n' + labels.join('\n');
                }
                """);
            if (visible.Contains(marker, StringComparison.Ordinal))
            {
                break;
            }
            await Task.Delay(250, ct);
        }

        Assert.Contains(marker, visible, StringComparison.Ordinal);
        await ScriptBrowserJourneyFixture.PauseIfRequestedAsync(page);
    }
}
