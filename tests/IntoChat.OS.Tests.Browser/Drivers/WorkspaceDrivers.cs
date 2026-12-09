using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Tests.Browser.Scenarios;
using Microsoft.Playwright;

namespace IntoChat.OS.Tests.Browser.Drivers;

/// <summary>
/// Anti-Corruption Layer for browser E2E tests: captures HTTP errors and enriches failures with
/// Flutter semantics tree identifiers and visible text without duplicating boilerplate in every test.
/// </summary>
internal sealed class BrowserTestSession
{
    public IPage Page { get; }
    public List<string> HttpErrors { get; } = [];

    public BrowserTestSession(IPage page)
    {
        Page = page;
        Page.Response += (_, response) =>
        {
            if (response.Status >= 400)
            {
                HttpErrors.Add($"{response.Status} {new Uri(response.Url).AbsolutePath}");
            }
        };
    }

    public async Task RunGuardedAsync(string contextName, Func<Task> action, CancellationToken ct)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            var visible = await Page.EvaluateAsync<string>(
                "() => document.querySelector('flt-semantics-host')?.innerText ?? '<no-semantics>'").WaitAsync(ct);
            var ids = await Page.ReadSemanticsIdentifiersAsync(ct);
            throw new Xunit.Sdk.XunitException(
                $"{contextName} E2E failed: {ex.Message}\nHTTP errors: [{string.Join(", ", HttpErrors)}]\nIdentifiers: [{string.Join(", ", ids.Take(80))}]\nVisible text:\n{visible[..Math.Min(1500, visible.Length)]}",
                ex);
        }

        Assert.Empty(HttpErrors);
    }

    public async Task WaitForTextContainsAsync(string expectedSubstring, CancellationToken ct)
    {
        try
        {
            await Page.WaitForFunctionAsync(
                "expected => (document.querySelector('flt-semantics-host')?.innerText ?? '').toLowerCase().includes(expected.toLowerCase())",
                expectedSubstring,
                new PageWaitForFunctionOptions { Timeout = 12_000 }).WaitAsync(ct);
            return;
        }
        catch (TimeoutException) { }

        var finalText = await Page.EvaluateAsync<string>("() => document.querySelector('flt-semantics-host')?.innerText ?? ''").WaitAsync(ct);
        Assert.Contains(expectedSubstring, finalText, StringComparison.OrdinalIgnoreCase);
    }

    public async Task WaitForTextNotContainsAsync(string unexpectedSubstring, CancellationToken ct)
    {
        try
        {
            await Page.WaitForFunctionAsync(
                "unexpected => !(document.querySelector('flt-semantics-host')?.innerText ?? '').toLowerCase().includes(unexpected.toLowerCase())",
                unexpectedSubstring,
                new PageWaitForFunctionOptions { Timeout = 12_000 }).WaitAsync(ct);
            return;
        }
        catch (TimeoutException) { }

        var finalText = await Page.EvaluateAsync<string>("() => document.querySelector('flt-semantics-host')?.innerText ?? ''").WaitAsync(ct);
        Assert.DoesNotContain(unexpectedSubstring, finalText, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Bounded-context driver for the Tasks workspace (<c>apps/tasks/view</c>).</summary>
internal sealed class TasksWorkspaceDriver(BrowserTestSession session, WebShellHost host)
{
    private IPage Page => session.Page;

    public async Task OpenAsync(CancellationToken ct)
    {
        await Page.GotoAsync(host.ShellFor("apps/tasks/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
        await Page.KeyedNode("tasks-shell").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);
        await Page.ChildNode(TasksApp.KanbanKey).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);
    }

    public async Task SeedAsync(CancellationToken ct, params (string Title, string Stage)[] seeds)
    {
        using var kernel = host.CreateKernelClient();
        var neuron = $"{host.Scope}/apps/tasks";

        for (var i = 0; i < seeds.Length; i++)
        {
            var (title, stage) = seeds[i];
            using var draftResp = await kernel.PostAsJsonAsync(
                $"/brains/{host.Scope}/act",
                new { neuron, target = ".", signal = "tasks.edit-draft", args = new { field = "title", value = title } },
                ct);
            Assert.True(draftResp.IsSuccessStatusCode, $"Failed to set task draft title '{title}': {(int)draftResp.StatusCode}");

            using var addResp = await kernel.PostAsJsonAsync(
                $"/brains/{host.Scope}/act",
                new { neuron, target = ".", signal = "tasks.add-task", args = new { } },
                ct);
            Assert.True(addResp.IsSuccessStatusCode, $"Failed to create seeded task '{title}': {(int)addResp.StatusCode}");

            if (!string.Equals(stage, "backlog", StringComparison.Ordinal))
            {
                var taskId = string.Create(CultureInfo.InvariantCulture, $"task-{i + 1}");
                using var moveResp = await kernel.PostAsJsonAsync(
                    $"/brains/{host.Scope}/act",
                    new { neuron, target = ".", signal = "tasks.move", args = new { taskId, stage } },
                    ct);
                Assert.True(moveResp.IsSuccessStatusCode, $"Failed to move seeded task '{taskId}' to '{stage}': {(int)moveResp.StatusCode}");
            }
        }
    }

    public async Task MoveCardRightAsync(string cardId, CancellationToken ct)
    {
        var card = Page.SemanticsId($"card:{cardId}").First;
        await card.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15_000 }).WaitAsync(ct);
        var byRole = card.GetByRole(AriaRole.Button, new() { Name = "Move right" }).First;
        var target = await byRole.CountAsync().WaitAsync(ct) > 0 ? byRole : card.Locator("[aria-label='Move right']").First;
        await target.ClickAsync(new() { Timeout = 15_000, Force = true }).WaitAsync(ct);
    }

    public async Task ServerMoveAsync(string taskId, string stage, CancellationToken ct)
    {
        using var kernel = host.CreateKernelClient();
        using var response = await kernel.PostAsJsonAsync(
            $"/brains/{host.Scope}/apps/tasks/request",
            new { operation = "move", input = JsonSerializer.Serialize(new { taskId, stage }) },
            ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    public async Task SelectTabAsync(string label, CancellationToken ct)
    {
        var strip = Page.ChildNode(TasksApp.TabsKey).First;
        await strip.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15_000 }).WaitAsync(ct);
        var byRole = strip.GetByRole(AriaRole.Tab, new() { Name = label, Exact = true }).First;
        var target = await byRole.CountAsync().WaitAsync(ct) > 0 ? byRole : strip.GetByText(label, new() { Exact = true }).First;
        await target.ClickAsync(new() { Timeout = 15_000, Force = true }).WaitAsync(ct);
    }

    public async Task WaitForStepperContainsAsync(string expectedSubstring, CancellationToken ct)
    {
        for (var i = 0; i < 60; i++)
        {
            var current = await Page.ReadSemanticsSubtreeTextAsync($"child:{TasksApp.StepperKey}", ct);
            if (current.Contains(expectedSubstring, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            await Page.WaitForTimeoutAsync(150).WaitAsync(ct);
        }
        Assert.Contains(expectedSubstring, await Page.ReadSemanticsSubtreeTextAsync($"child:{TasksApp.StepperKey}", ct), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Bounded-context driver for the Settings workspace (<c>apps/settings/view</c>).</summary>
internal sealed class SettingsWorkspaceDriver(BrowserTestSession session, WebShellHost host)
{
    private IPage Page => session.Page;

    public async Task OpenAsync(CancellationToken ct)
    {
        await Page.GotoAsync(host.ShellFor("apps/settings/view"), new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(ct);
        await Page.KeyedNode("settings-shell").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60_000 }).WaitAsync(ct);
        // Wait for the initial General section and its child controls to finish mounting before driving server-side navigation
        // so in-flight child GETs don't race section disposal and produce spurious 404s.
        await session.WaitForTextContainsAsync("Appearance & Regional Preferences", ct);
    }

    public async Task NavigateSectionAsync(string section, CancellationToken ct)
    {
        using var kernel = host.CreateKernelClient();
        using var response = await kernel.PostAsJsonAsync(
            $"/brains/{host.Scope}/apps/settings/request",
            new { operation = "navigate", input = JsonSerializer.Serialize(new { section }) },
            ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }
}
