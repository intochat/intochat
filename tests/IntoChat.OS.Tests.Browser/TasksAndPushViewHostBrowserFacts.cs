using System.Globalization;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Tests.Browser.Drivers;
using IntoChat.OS.Tests.Browser.Scenarios;
using Microsoft.Playwright;

namespace IntoChat.OS.Tests.Browser;

[Collection(nameof(WebShellCollection))]
public sealed class TasksAndPushViewHostBrowserFacts(WebShellHost host)
{
    private const int StudioViewportWidth = 1440;
    private const int StudioViewportHeight = 900;

    [Fact]
    public async Task Tasks_workspace_renders_full_bleed_kanban_stepper_and_tabs_at_1440x900_without_http_errors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = await host.NewBrowserContextAsync(StudioViewportWidth, StudioViewportHeight, ct);
        var session = new BrowserTestSession(await context.NewPageAsync());
        var page = session.Page;
        var tasks = new TasksWorkspaceDriver(session, host);

        await tasks.OpenAsync(ct);

        await session.RunGuardedAsync("TasksApp", async () =>
        {
            // 1. Hard 1440x900 geometry & zero-clutter assertions: full-bleed kanban child (>= 70%h = >= 630px), <= 52px header, no ui.* neuron
            foreach (var oldKind in new[] { "ui.command-bar", "ui.kanban", "ui.stepper", "ui.tabs", "ui.table" })
            {
                Assert.Equal(0, await page.SemanticsPrefix($"neuron:{oldKind}:").CountAsync().WaitAsync(ct));
            }
            await page.ChildNode(TasksApp.TabsKey).First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15_000 }).WaitAsync(ct);
            await page.ChildNode(TasksApp.KanbanKey).First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15_000 }).WaitAsync(ct);

            var kanbanBox = await page.ChildNode(TasksApp.KanbanKey).WaitForBoxAsync(minWidth: 450f, minHeight: 630f, ct);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[GEOMETRY] Tasks Studio Kanban Board: {kanbanBox.Format(StudioViewportWidth, StudioViewportHeight)}"));
            Assert.True(
                kanbanBox.HeightRatio(StudioViewportHeight) >= 0.70f && kanbanBox.Height >= 630f,
                string.Create(CultureInfo.InvariantCulture, $"TasksApp kanban must occupy >= 70% of 900px viewport (>= 630px), measured: {kanbanBox.Format(StudioViewportWidth, StudioViewportHeight)}"));
            Assert.True(
                kanbanBox.Y <= 52f,
                string.Create(CultureInfo.InvariantCulture, $"TasksApp top header must be <= 52px (kanban Y <= 52px), measured: {kanbanBox.Format(StudioViewportWidth, StudioViewportHeight)}"));

            // Seed tasks first: TasksApp renders the right-hand inspector & stepper once a task is selected.
            await tasks.SeedAsync(
                ct,
                ("Audit neuron contracts & invariants", "done"),
                ("Reboot Tasks onto AggregateScreen", "in-progress"),
                ("Verify Kanban & Stepper push sync", "backlog"));

            foreach (var cardId in new[] { "task-1", "task-2", "task-3" })
            {
                await page.SemanticsId($"card:{cardId}").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15_000 }).WaitAsync(ct);
            }

            await page.ChildNode(TasksApp.StepperKey).First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 15_000 }).WaitAsync(ct);

            var stepperInitial = await page.ReadSemanticsSubtreeTextAsync($"child:{TasksApp.StepperKey}", ct);
            Assert.Contains("Backlog", stepperInitial, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Done", stepperInitial, StringComparison.OrdinalIgnoreCase);

            // 2. Move seeded backlog card task-3 ("Verify Kanban & Stepper push sync") right -> In Progress
            await tasks.MoveCardRightAsync("task-3", ct);
            await session.WaitForTextContainsAsync("Moved 'Verify Kanban & Stepper push sync' to In Progress.", ct);
            await tasks.WaitForStepperContainsAsync("Verify Kanban & Stepper push sync", ct);

            // 3. The inspector's Advance button moves task-3 from In Progress to Review; board and stepper redraw from Tasks' props
            await page.ClickButtonAsync("tasks:advance", ct);
            await session.WaitForTextContainsAsync("Moved 'Verify Kanban & Stepper push sync' to Review.", ct);

            // 4. The tab strip child switches to Table, Approvals and back to Board via ViewHost push
            await tasks.SelectTabAsync("Table", ct);
            await page.ChildNode(TasksApp.TableKey).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15_000 }).WaitAsync(ct);
            var tableBox = await page.ChildNode(TasksApp.TableKey).WaitForBoxAsync(minWidth: 450f, minHeight: 630f, ct);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[GEOMETRY] Tasks Studio Table View: {tableBox.Format(StudioViewportWidth, StudioViewportHeight)}"));
            Assert.True(
                tableBox.HeightRatio(StudioViewportHeight) >= 0.70f && tableBox.Y <= 52f,
                string.Create(CultureInfo.InvariantCulture, $"TasksApp table must occupy >= 70%h with <= 52px header, measured: {tableBox.Format(StudioViewportWidth, StudioViewportHeight)}"));

            await tasks.SelectTabAsync("Approvals", ct);
            await page.WaitForTimeoutAsync(200).WaitAsync(ct);

            await tasks.SelectTabAsync("Board", ct);
            await page.ChildNode(TasksApp.KanbanKey).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15_000 }).WaitAsync(ct);

            // 5. Exercise compact top-bar "New Task" button (tasks:add -> task-4 on the board)
            await page.ClickButtonAsync("tasks:add", ct);
            await page.SemanticsId("card:task-4").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15_000 }).WaitAsync(ct);

            // 6. Out-of-band server-side TasksMove (ZERO browser clicks!) -> pushes task-4 into Done
            await tasks.ServerMoveAsync("task-4", "done", ct);
            await session.WaitForTextContainsAsync("Moved 'Task #4' to Done.", ct);
        }, ct);
    }

    [Fact]
    public async Task ViewHost_pushes_server_side_screen_updates_into_chromium_with_zero_browser_clicks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = await host.NewBrowserContextAsync(StudioViewportWidth, StudioViewportHeight, ct);
        var session = new BrowserTestSession(await context.NewPageAsync());
        var settings = new SettingsWorkspaceDriver(session, host);

        await settings.OpenAsync(ct);

        await session.RunGuardedAsync("Push ViewHost", async () =>
        {
            // 1. Server-side SettingsNavigate -> switches SettingsApp to Billing section in Chromium with zero browser clicks
            await settings.NavigateSectionAsync("billing", ct);
            await session.WaitForTextContainsAsync("Rule-guarded monthly spend caps", ct);

            // 2. Second server-side SettingsNavigate -> restores General section cleanly with zero browser clicks
            await settings.NavigateSectionAsync("general", ct);
            await session.WaitForTextNotContainsAsync("Rule-guarded monthly spend caps", ct);
        }, ct);
    }
}
