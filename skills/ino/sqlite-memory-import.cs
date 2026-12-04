// Reusable IntoChat OS C# Behavior Skill: ino/sqlite-memory-import.cs
// Inspects and queries Calendar & Plaud SQLite exports exclusively through the public ISqlite neuron contract
// and triggers IMemoryIngestor to populate IVectorMemoryIndex, IRelateGraph, context/personal.standing, and ITasks.

using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Sqlite;

public static class SqliteMemoryImportSkill
{
    public static async Task<MemoryIngestReport> RunAsync(
        DigitalBrain.Brains.IBrain brain,
        string? calendarConnectionKey,
        string? plaudConnectionKey)
    {
        if (!string.IsNullOrWhiteSpace(calendarConnectionKey))
        {
            var calDb = brain.Get<ISqlite>(calendarConnectionKey);
            var schema = await calDb.ReadSchema(new ReadSqliteSchema());
            if (schema.Tables.Count == 0)
            {
                throw new InvalidOperationException($"Calendar SQLite connection '{calendarConnectionKey}' has no tables.");
            }
        }

        if (!string.IsNullOrWhiteSpace(plaudConnectionKey))
        {
            var plaudDb = brain.Get<ISqlite>(plaudConnectionKey);
            var schema = await plaudDb.ReadSchema(new ReadSqliteSchema());
            if (schema.Tables.Count == 0)
            {
                throw new InvalidOperationException($"Plaud SQLite connection '{plaudConnectionKey}' has no tables.");
            }
        }

        var ingestor = brain.Get<IMemoryIngestor>();
        return await ingestor.ImportSqliteExports(
            string.IsNullOrWhiteSpace(calendarConnectionKey) ? null : $"sqlite:{calendarConnectionKey}",
            string.IsNullOrWhiteSpace(plaudConnectionKey) ? null : $"sqlite:{plaudConnectionKey}");
    }
}
