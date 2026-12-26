using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using Orleans;
using Orleans.Runtime;

namespace ArtCraft.Software.Suite.Internal;

[GenerateSerializer, Alias("gridcraft.screen-state")]
internal sealed record GridCraftScreenState(
    [property: Id(0)] string WorkbookName = "Sheet1",
    [property: Id(1)] string LastFormula = "",
    [property: Id(2)] string Status = "Ready")
{
    public GridCraftScreenState() : this("Sheet1", "", "Ready") { }
}

[Signal("gridcraft.screen.eval")]
public sealed record GridCraftEvalFormula(string Value = "") : Signal;

[GrainType("app.gridcraft")]
[Screen("app.gridcraft", Title = "GridCraft", Icon = "table", Category = "Studios", Dock = 4)]
internal sealed class GridCraftScreen(
    [PersistentState("gridcraft-screen", "brain-state")] IPersistentState<GridCraftScreenState> state)
    : Screen<GridCraftScreenState>(state)
{
    protected override View Render(GridCraftScreenState s) => new("GridCraft",
        Ui.VStack(
            Space.Md,
            Ui.Heading("GridCraft", 2, s.WorkbookName),
            Ui.TextBox("textbox:formula", "Formula", new GridCraftEvalFormula(), value: s.LastFormula, placeholder: "=SUM(B2:B10)"),
            Ui.StatusPill(StatusKind.Done, s.Status)));

    [On]
    public Task On(GridCraftEvalFormula msg)
        => Show(State with { LastFormula = msg.Value.Trim(), Status = "Evaluated" });
}
