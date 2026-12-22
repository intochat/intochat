using DigitalBrain;

namespace IntoChat.OS.Apps.Data;

[Signal("data.open")]
public sealed partial record DataStudioOpen(string? Source = null) : Signal;

[Signal("data.query")]
public sealed partial record DataStudioQuery(string? Query = null) : Signal;

[Signal("data.edit-query")]
public sealed partial record DataStudioEditQuery(string? Value = null) : Signal;

[Signal("data.execute-query")]
public sealed partial record DataStudioExecuteQuery(string? Query = null) : Signal;

[Signal("data.group-by")]
public sealed partial record DataStudioGroupBy(string? Column = null, string? Function = null) : Signal;

[Signal("data.switch-chart")]
public sealed partial record DataStudioSwitchChart(string? Kind = null) : Signal;

[Signal("data.export-csv")]
public sealed partial record DataStudioExportCsv(string? TargetPath = null) : Signal;

[Signal("data.to-markdraw")]
public sealed partial record DataStudioToMarkdraw(string? Document = null) : Signal;
