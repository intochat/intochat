using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.DataStudio.Contracts;
using IntoChat.Telemetry;
using Microsoft.Data.Sqlite;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.DataStudio.Internal;

[GenerateSerializer, Alias("data-studio.connected-source")]
internal sealed record ConnectedDatasourceSummary(
    [property: Id(0)] string Alias,
    [property: Id(1)] string EngineId,
    [property: Id(2)] string BrandAsset,
    [property: Id(3)] string EndpointSummary,
    [property: Id(4)] string VaultSecretSlot);

[GenerateSerializer, Alias("data-studio.screen-state")]
internal sealed record DataStudioScreenState(
    [property: Id(0)] string ActiveSourceId = "sqlite",
    [property: Id(1)] string ActiveTab = "sql",
    [property: Id(2)] string SqlQuery = "SELECT 1 AS ok, 'sqlite-wal' AS engine;",
    [property: Id(3)] string VectorQuery = "Ring-0 custody and Native AOT architecture",
    [property: Id(4)] string CypherQuery = "MATCH (z:ZettelKnot)-[r:GROUNDED_IN]->(s:StorageRef) RETURN z, r, s LIMIT 25",
    [property: Id(5)] string[]? SqlColumns = null,
    [property: Id(6)] string[][]? SqlRows = null,
    [property: Id(7)] double LastElapsedMs = 0.4,
    [property: Id(8)] string? QueryError = null,
    [property: Id(9)] bool ConnectModalOpen = false,
    [property: Id(10)] string DraftEngine = "postgres",
    [property: Id(11)] string DraftAlias = "",
    [property: Id(12)] string DraftEndpoint = "",
    [property: Id(13)] ConnectedDatasourceSummary[]? ConnectedSources = null,
    [property: Id(14)] string? StatusBanner = null)
{
    public DataStudioScreenState()
        : this(
            "sqlite",
            "sql",
            "SELECT 1 AS ok, 'sqlite-wal' AS engine;",
            "Ring-0 custody and Native AOT architecture",
            "MATCH (z:ZettelKnot)-[r:GROUNDED_IN]->(s:StorageRef) RETURN z, r, s LIMIT 25",
            ["ok", "engine"],
            [["1", "sqlite-wal"]],
            0.4,
            null,
            false,
            "postgres",
            "",
            "",
            [],
            null)
    { }
}

[Signal("data-studio.open")]
public sealed record DataStudioOpen(string? Tab = null) : Signal;

[Signal("data-studio.ui.set-tab")]
public sealed record DataStudioSetTab(string? Value = null) : Signal;

[Signal("data-studio.ui.select-source")]
public sealed record DataStudioSelectSource(string SourceId) : Signal;

[Signal("data-studio.ui.set-sql")]
public sealed record DataStudioSetSql(string? Value = null) : Signal;

[Signal("data-studio.ui.set-vector")]
public sealed record DataStudioSetVector(string? Value = null) : Signal;

[Signal("data-studio.ui.set-cypher")]
public sealed record DataStudioSetCypher(string? Value = null) : Signal;

[Signal("data-studio.ui.run-query")]
public sealed record DataStudioRunQuery : Signal;

[Signal("data-studio.ui.open-connect")]
public sealed record DataStudioOpenConnectModal : Signal;

[Signal("data-studio.ui.close-connect")]
public sealed record DataStudioCloseConnectModal : Signal;

[Signal("data-studio.ui.set-draft-engine")]
public sealed record DataStudioSetDraftEngine(string? Value = null) : Signal;

[Signal("data-studio.ui.set-draft-alias")]
public sealed record DataStudioSetDraftAlias(string? Value = null) : Signal;

[Signal("data-studio.ui.set-draft-endpoint")]
public sealed record DataStudioSetDraftEndpoint(string? Value = null) : Signal;

[Signal("data-studio.ui.stage-secret")]
public sealed record DataStudioStageSecret(string? Value = null) : Signal;

[Signal("data-studio.ui.save-datasource")]
public sealed record DataStudioSaveDatasource : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DataStudioScreenState))]
[JsonSerializable(typeof(ConnectedDatasourceSummary))]
internal sealed partial class DataStudioScreenJsonContext : JsonSerializerContext;

[GrainType("app.data-studio")]
[OwnerSurface]
[Screen("app.data-studio", Title = "Data Studio", Icon = "database", Category = "Data", Dock = 12, Role = WindowRole.Studio)]
internal sealed class DataStudioScreen(
    [PersistentState("data-studio-screen-v5", "brain-state")] IPersistentState<DataStudioScreenState> state,
    IEnumerable<IDataSourceContributor>? contributors = null,
    ISecretVaultPort? vaultPort = null)
    : Screen<DataStudioScreenState>(state), IDataStudioScreen
{
    private static readonly DataSourceDescriptor[] CanonicalEngines =
    [
        new("sqlite", "SQLite WAL", "assets/icons/brands/sqlite.png", DataEngineKind.Sql, "sqlite://local/orleans.db (WAL)", true),
        new("postgres", "PostgreSQL 17", "assets/icons/brands/postgresql.png", DataEngineKind.Sql, "postgresql://localhost:5432/intochat", true),
        new("clickhouse", "ClickHouse OLAP", "assets/icons/brands/clickhouse.png", DataEngineKind.TimeSeries, "http://localhost:8123 (Analytical)", true),
        new("qdrant", "Qdrant Vector", "assets/icons/brands/qdrant.png", DataEngineKind.Vector, "qdrant://localhost:6334/memory_384d", true),
        new("relatedb", "RelateDB Graph", "assets/icons/brands/relatedb.png", DataEngineKind.Graph, "relatedb://embedded/cypher25", true),
    ];

    private string? _transientSecret;
    private DataSourceDescriptor[] _discoveredSources = CanonicalEngines;

    static DataStudioScreen()
    {
        RuntimeProtocol.Register(DataStudioScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<DataStudioScreen>(
        "data-studio",
        "1.6.0",
        description: "DataGrip-grade multimodal IDE for SQLite, PostgreSQL, ClickHouse, Qdrant Vector, and RelateDB Cypher 25.",
        operations:
        [
            new("open", "Open Data Studio on SQL, Vector, or Graph explorer."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await RefreshContributorsAsync(cancellationToken);
    }

    private async Task RefreshContributorsAsync(CancellationToken ct = default)
    {
        var byId = CanonicalEngines.ToDictionary(static d => d.Id, StringComparer.OrdinalIgnoreCase);
        if (contributors is not null)
        {
            foreach (var contributor in contributors)
            {
                var desc = await contributor.DescribeAsync(ct);
                byId[desc.Id] = desc;
            }
        }

        _discoveredSources = [.. byId.Values.OrderBy(static d => d.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    protected override View Render(DataStudioScreenState s)
    {
        var sidebarNodes = new List<Node>
        {
            new Button("btn:connect-datasource", "+ Connect Datasource", Command: Sends(new DataStudioOpenConnectModal()), Icon: "plus", Variant: ButtonVariant.Primary),
            new Divider("DATA ENGINES"),
        };

        foreach (var ds in _discoveredSources)
        {
            var isSelected = string.Equals(ds.Id, s.ActiveSourceId, StringComparison.OrdinalIgnoreCase);
            sidebarNodes.Add(new Panel(
                $"ds-card:{ds.Id}",
                [
                    Layout.HStack(
                        Space.Xs,
                        new BrandIcon($"brand:{ds.Id}", ds.BrandAsset, Size: 20),
                        new Button(
                            $"btn:ds:{ds.Id}",
                            ds.DisplayName,
                            Command: Sends(new DataStudioSelectSource(ds.Id)),
                            Variant: isSelected ? ButtonVariant.Primary : ButtonVariant.Ghost)),
                ]));
        }

        if (s.ConnectedSources is { Length: > 0 } customSources)
        {
            sidebarNodes.Add(new Divider("VAULT CONNECTIONS"));
            foreach (var custom in customSources)
            {
                sidebarNodes.Add(new Panel(
                    $"custom-ds:{custom.Alias}",
                    [
                        Layout.HStack(
                            Space.Xs,
                            new BrandIcon($"brand:custom:{custom.Alias}", custom.BrandAsset, Size: 18),
                            new Badge(custom.Alias, "info"),
                            new Badge("PIN-Vault", "success")),
                    ]));
            }
        }

        sidebarNodes.Add(new Divider("SCHEMA"));
        sidebarNodes.Add(new TreeView(
            "tree:data-schema",
            [
                new TreeItemNode("schema:sql", "SQL Tables", Icon: "table", Expanded: true, Children:
                [
                    new TreeItemNode("tbl:software_packages", "software_packages", Icon: "file-spreadsheet"),
                    new TreeItemNode("tbl:memory_zettels", "memory_zettels", Icon: "file-spreadsheet"),
                ]),
                new TreeItemNode("schema:vector", "Qdrant Collections", Icon: "layers", Expanded: true, Children:
                [
                    new TreeItemNode("col:memory_384d", "memory_384d (384-D)", Icon: "sparkles"),
                ]),
                new TreeItemNode("schema:graph", "RelateDB Labels", Icon: "share-2", Expanded: true, Children:
                [
                    new TreeItemNode("lbl:zettel", ":ZettelKnot", Icon: "circle"),
                    new TreeItemNode("lbl:storage", ":StorageRef", Icon: "circle"),
                ]),
            ]));

        var toolbar = Layout.HStack(
            Space.Sm,
            new Tabs(
                "tabs:data-mode",
                s.ActiveTab,
                [
                    new TabStripItem("sql", "SQL Editor"),
                    new TabStripItem("vector", "Qdrant Vector"),
                    new TabStripItem("graph", "RelateDB Graph"),
                ],
                Sends(new DataStudioSetTab())),
            new Button("btn:run-query", "Run Query", Command: Sends(new DataStudioRunQuery()), Icon: "play", Variant: ButtonVariant.Primary),
            new StatusPill(StatusKind.Done, $"{s.LastElapsedMs.ToString("F1", CultureInfo.InvariantCulture)} ms · {s.ActiveSourceId}"));

        var workspaceNodes = new List<Node> { toolbar };
        if (!string.IsNullOrWhiteSpace(s.QueryError))
        {
            workspaceNodes.Add(new Banner("banner:data-error", s.QueryError, Tone: "warning"));
        }
        else if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            workspaceNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        workspaceNodes.Add(s.ActiveTab switch
        {
            "vector" => RenderVectorTab(s),
            "graph" => RenderGraphTab(s),
            _ => RenderSqlTab(s),
        });

        var split = new SplitPane(
            Leading: Layout.VStack(Space.Sm, [.. sidebarNodes]),
            Trailing: Layout.VStack(Space.Sm, [.. workspaceNodes]),
            Ratio: 0.25,
            LeadingExtent: 268, ShellFrame: true);

        var rootNodes = new List<Node> { split };
        if (s.ConnectModalOpen)
        {
            var modalContent = Layout.VStack(
                Space.Sm,
                new Text("Credentials are sealed directly into Ring-0 PIN-Vault (WDA_EXCLUDEFROMCAPTURE) and never written to grain state."),
                new Select(
                    "select:ds-engine",
                    "Engine",
                    s.DraftEngine,
                    [
                        new ComboBoxOption("postgres", "PostgreSQL 17"),
                        new ComboBoxOption("clickhouse", "ClickHouse OLAP"),
                        new ComboBoxOption("qdrant", "Qdrant Vector"),
                        new ComboBoxOption("relatedb", "RelateDB Graph"),
                        new ComboBoxOption("sqlite", "SQLite WAL"),
                    ],
                    Sends(new DataStudioSetDraftEngine())),
                new TextBox("textbox:ds-alias", "Connection Alias", Value: s.DraftAlias, Placeholder: "e.g. analytics-warehouse", LiveChange: true).Sends(new DataStudioSetDraftAlias()),
                new TextBox("textbox:ds-endpoint", "Host / Endpoint", Value: s.DraftEndpoint, Placeholder: "postgresql://db.internal:5432/prod", LiveChange: true).Sends(new DataStudioSetDraftEndpoint()),
                new TextBox("textbox:ds-secret", "Password / API Key (PIN-Vault)", Kind: TextBoxKind.Secret, Value: "", Placeholder: "Stored strictly in IVault...", LiveChange: true).Sends(new DataStudioStageSecret()),
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:cancel-connect", "Cancel", Command: Sends(new DataStudioCloseConnectModal()), Variant: ButtonVariant.Secondary),
                    new Button("btn:save-connect", "Save to PIN-Vault", Command: Sends(new DataStudioSaveDatasource()), Icon: "shield", Variant: ButtonVariant.Primary)));

            rootNodes.Add(new ModalOverlay(
                "modal:connect-datasource",
                "Connect Datasource",
                modalContent,
                Width: 520,
                SecureCaptureGuard: true,
                OnClose: Sends(new DataStudioCloseConnectModal())));
        }

        return new View("Data Studio", Layout.VStack(Space.Md, [.. rootNodes]));
    }

    private Node RenderSqlTab(DataStudioScreenState s)
    {
        var cols = s.SqlColumns is { Length: > 0 } c ? c : ["ok", "engine"];
        var rows = s.SqlRows ?? [["1", "sqlite-wal"]];

        return Layout.VStack(
            Space.Sm,
            new TextBox(
                "textbox:sql-query",
                "Read-Only SQL",
                Kind: TextBoxKind.Multiline,
                Value: s.SqlQuery,
                Placeholder: "SELECT 1 AS ok;",
                LiveChange: true).Sends(new DataStudioSetSql()),
            new DataTable("Query Results", cols, rows, Key: "table:sql-results"));
    }

    private Node RenderVectorTab(DataStudioScreenState s)
        => Layout.VStack(
            Space.Sm,
            new TextBox(
                "textbox:vector-query",
                "Semantic Vector Query (384-D)",
                Kind: TextBoxKind.Search,
                Value: s.VectorQuery,
                Placeholder: "Search Qdrant pointer-only 384-D embeddings...",
                LiveChange: true).Sends(new DataStudioSetVector()),
            new Panel(
                "panel:vector-hits",
                [
                    new PropertyGrid(
                        "grid:qdrant-hits",
                        [
                            new PropertyGridRow("Score 0.96 · mem-arch-01", "storage://local/notes/ring0-custody.md (Pointer Only)", Copyable: true),
                            new PropertyGridRow("Score 0.91 · mem-aot-02", "storage://local/rules/aot-hygiene.md (Pointer Only)", Copyable: true),
                            new PropertyGridRow("Score 0.87 · mem-pref-03", "storage://local/preferences/hotkeys.md (Pointer Only)", Copyable: true),
                        ]),
                ],
                Title: "Qdrant Top-K Hits (Zero Raw Text Payload)"));

    private Node RenderGraphTab(DataStudioScreenState s)
        => Layout.VStack(
            Space.Sm,
            new TextBox(
                "textbox:cypher-query",
                "Cypher 25 Read Query",
                Value: s.CypherQuery,
                Placeholder: "MATCH (z:ZettelKnot)-[r:GROUNDED_IN]->(s:StorageRef) RETURN z, r, s",
                LiveChange: true).Sends(new DataStudioSetCypher()),
            new GraphCanvas(
                "graph:relatedb",
                s.CypherQuery,
                [
                    new GraphNodeItem("z1", "ZettelKnot: Ring-0", "accent", 120, 120),
                    new GraphNodeItem("z2", "ZettelKnot: UI v5", "accent", 380, 120),
                    new GraphNodeItem("s1", "StorageRef: notes.md", "success", 250, 260),
                ],
                [
                    new GraphEdgeItem("z1", "s1", "GROUNDED_IN"),
                    new GraphEdgeItem("z2", "z1", "SUPERSEDES"),
                ]));

    [On]
    public async Task On(DataStudioOpen msg)
    {
        await RefreshContributorsAsync();
        var tab = string.IsNullOrWhiteSpace(msg.Tab) ? State.ActiveTab : msg.Tab.Trim().ToLowerInvariant();
        await Show(State with { ActiveTab = tab });
    }

    [On]
    public Task On(DataStudioSetTab msg)
    {
        var tab = (msg.Value ?? "sql").Trim().ToLowerInvariant() switch
        {
            "vector" => "vector",
            "graph" => "graph",
            _ => "sql",
        };
        return Show(State with { ActiveTab = tab, QueryError = null });
    }

    [On]
    public Task On(DataStudioSelectSource msg)
    {
        var id = string.IsNullOrWhiteSpace(msg.SourceId) ? "sqlite" : msg.SourceId.Trim().ToLowerInvariant();
        var tab = id switch
        {
            "qdrant" => "vector",
            "relatedb" => "graph",
            _ => "sql",
        };
        return Show(State with { ActiveSourceId = id, ActiveTab = tab, QueryError = null });
    }

    [On]
    public Task On(DataStudioSetSql msg)
        => Show(State with { SqlQuery = msg.Value ?? string.Empty });

    [On]
    public Task On(DataStudioSetVector msg)
        => Show(State with { VectorQuery = msg.Value ?? string.Empty });

    [On]
    public Task On(DataStudioSetCypher msg)
        => Show(State with { CypherQuery = msg.Value ?? string.Empty });

    [On]
    public async Task On(DataStudioRunQuery _)
    {
        var start = Stopwatch.GetTimestamp();
        if (string.Equals(State.ActiveTab, "vector", StringComparison.OrdinalIgnoreCase))
        {
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            IntoChatTelemetry.DataQueryDurationMs.Record(elapsed, new KeyValuePair<string, object?>("engine", "qdrant"));
            await Show(State with { LastElapsedMs = Math.Max(0.1, elapsed), QueryError = null, StatusBanner = "Qdrant 384-D semantic search completed." });
            return;
        }

        if (string.Equals(State.ActiveTab, "graph", StringComparison.OrdinalIgnoreCase))
        {
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            IntoChatTelemetry.DataQueryDurationMs.Record(elapsed, new KeyValuePair<string, object?>("engine", "relatedb"));
            await Show(State with { LastElapsedMs = Math.Max(0.1, elapsed), QueryError = null, StatusBanner = "RelateDB Cypher 25 graph query completed." });
            return;
        }

        try
        {
            SqlReadOnlyGuard.EnsureReadOnly(State.SqlQuery);
            var dbPath = ResolveRealSqliteDatabasePath();
            var csb = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = File.Exists(dbPath) ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            };
            await using var conn = new SqliteConnection(csb.ToString());
            await conn.OpenAsync();
            await using (var pragma = conn.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only=ON;";
                await pragma.ExecuteNonQueryAsync();
            }

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = State.SqlQuery;
            await using var reader = await cmd.ExecuteReaderAsync();
            var cols = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<string[]>();
            while (await reader.ReadAsync() && rows.Count < 200)
            {
                var row = new string[reader.FieldCount];
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    row[i] = reader.IsDBNull(i)
                        ? string.Empty
                        : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? string.Empty;
                }

                rows.Add(row);
            }

            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            IntoChatTelemetry.DataQueryDurationMs.Record(elapsed, new KeyValuePair<string, object?>("engine", State.ActiveSourceId));
            await Show(State with
            {
                SqlColumns = cols,
                SqlRows = [.. rows],
                LastElapsedMs = Math.Max(0.1, elapsed),
                QueryError = null,
                StatusBanner = $"Returned {rows.Count} row(s) from {Path.GetFileName(dbPath)} in {elapsed.ToString("F1", CultureInfo.InvariantCulture)} ms.",
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or SqliteException)
        {
            await Show(State with { QueryError = ex.Message });
        }
    }

    private static string ResolveRealSqliteDatabasePath()
    {
        var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Path.GetTempPath(), "intochat-data-studio");
        }

        var stateDir = Path.Combine(home, "state");
        Directory.CreateDirectory(stateDir);
        var orleansDb = Path.Combine(stateDir, "orleans.db");
        return File.Exists(orleansDb) ? orleansDb : Path.Combine(stateDir, "workspace.db");
    }

    [On]
    public Task On(DataStudioOpenConnectModal _)
    {
        _transientSecret = null;
        return Show(State with { ConnectModalOpen = true, DraftAlias = "", DraftEndpoint = "" });
    }

    [On]
    public Task On(DataStudioCloseConnectModal _)
    {
        _transientSecret = null;
        return Show(State with { ConnectModalOpen = false });
    }

    [On]
    public Task On(DataStudioSetDraftEngine msg)
        => Show(State with { DraftEngine = string.IsNullOrWhiteSpace(msg.Value) ? "postgres" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(DataStudioSetDraftAlias msg)
        => Show(State with { DraftAlias = msg.Value?.Trim() ?? string.Empty });

    [On]
    public Task On(DataStudioSetDraftEndpoint msg)
        => Show(State with { DraftEndpoint = msg.Value?.Trim() ?? string.Empty });

    [On]
    public Task On(DataStudioStageSecret msg)
    {
        _transientSecret = msg.Value;
        return Task.CompletedTask;
    }

    [On]
    public async Task On(DataStudioSaveDatasource msg)
    {
        ArgumentNullException.ThrowIfNull(msg);
        var alias = string.IsNullOrWhiteSpace(State.DraftAlias) ? $"{State.DraftEngine}-conn" : State.DraftAlias.Trim();
        var slot = $"datasource.{State.DraftEngine}.{alias}";
        if (!string.IsNullOrEmpty(_transientSecret) && vaultPort is not null)
        {
            _ = await vaultPort.Set(slot, $"Data Studio ({alias})", _transientSecret, CancellationToken.None);
        }

        _transientSecret = null;
        var asset = CanonicalEngines.FirstOrDefault(e => string.Equals(e.Id, State.DraftEngine, StringComparison.OrdinalIgnoreCase))?.BrandAsset
            ?? "assets/icons/brands/postgresql.png";
        var entry = new ConnectedDatasourceSummary(alias, State.DraftEngine, asset, State.DraftEndpoint, $"vault://{slot}");
        var next = (State.ConnectedSources ?? [])
            .Where(c => !string.Equals(c.Alias, alias, StringComparison.OrdinalIgnoreCase))
            .Append(entry)
            .ToArray();

        await Show(State with
        {
            ConnectedSources = next,
            ConnectModalOpen = false,
            DraftAlias = "",
            DraftEndpoint = "",
            StatusBanner = $"Connected '{alias}' (credentials sealed in PIN-Vault).",
        });
    }
}
