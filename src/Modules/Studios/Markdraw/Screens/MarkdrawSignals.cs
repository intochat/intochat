using DigitalBrain;

namespace IntoChat.Markdraw.Screens;

[Signal("markdraw.open")]
public sealed partial record MarkdrawOpen(string? Document = null, string? Template = null) : Signal;

[Signal("markdraw.read-canvas")]
public sealed partial record MarkdrawReadCanvas(string? Document = null) : Signal;

[Signal("markdraw.sync-scene")]
public sealed partial record MarkdrawSyncScene(string? Content = null, string? Document = null, string? Format = null) : Signal;

[Signal("markdraw.patch-elements")]
public sealed partial record MarkdrawPatchElements(string? Prompt = null, string? AddOrUpdateDsl = null, string? RemoveIdsCsv = null, string? Document = null) : Signal;

[Signal("markdraw.from-data")]
public sealed partial record MarkdrawFromData(string? Title = null, string? ColumnsCsv = null, string? RowsSummary = null, string? SourceUri = null, string? Document = null) : Signal;

[Signal("markdraw.save")]
public sealed partial record MarkdrawSave(string? Document = null, string? Content = null) : Signal;

[Signal("markdraw.export")]
public sealed partial record MarkdrawExport(string? Format = null, string? TargetPath = null) : Signal;

[Signal("markdraw.select-tool")]
public sealed partial record MarkdrawSelectTool(string? Tool = null) : Signal;

[Signal("markdraw.set-zoom")]
public sealed partial record MarkdrawSetZoom(int Percent = 100) : Signal;

[Signal("markdraw.select-layer")]
public sealed partial record MarkdrawSelectLayer(int Layer = 1) : Signal;

[Signal("markdraw.switch-template")]
public sealed partial record MarkdrawSwitchTemplate(string? Template = null) : Signal;

[Signal("markdraw.set-view-lens")]
public sealed partial record MarkdrawSetViewLens(string? Lens = null, string? Id = null) : Signal;

[Signal("markdraw.select-element")]
public sealed partial record MarkdrawSelectElement(string? ElementId = null, string? Id = null) : Signal;
