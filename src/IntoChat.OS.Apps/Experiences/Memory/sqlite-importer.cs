using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;

// Universal SQLite -> RelateDB + Qdrant behavior script (Calendar, Plaud, or any SQLite export).
// Runs directly on top of typed neurons (IRelateGraph + IQdrant) with zero Aspire/CLI product logic.
await foreach (var ev in Brain.On<SqliteImportRequested>(ct: ct))
{
    var req = ev.Signal;
    if (string.IsNullOrWhiteSpace(req.SqlitePath)) { continue; }

    var relate = Brain.Get<IRelateGraph>();
    var qdrant = Brain.Get<IQdrant>();

    var completed = await SqliteImportOrchestrator.ImportAsync(relate, qdrant, req, ct: ct);
    await Brain.Emit(completed, ct);
}
