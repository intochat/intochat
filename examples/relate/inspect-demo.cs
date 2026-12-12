#!/usr/bin/env -S dotnet --
#:package Ambystech.Relate@1.1.0
#:property ManagePackageVersionsCentrally=false
#:property PublishAot=false
// Zero-Docker 5-second RelateDB store inspector for judges:
// Run from repo root: `dotnet run examples/relate/inspect-demo.cs` (or pass a custom Cypher 25 query as arg 1).
using Ambystech.Relate;

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var storePath = File.Exists(Path.Combine(root, "demo-memory.rl"))
    ? Path.Combine(root, "demo-memory.rl")
    : Path.Combine(Directory.GetCurrentDirectory(), "examples", "relate", "demo-memory.rl");

if (!File.Exists(storePath))
{
    Console.Error.WriteLine($"Store not found at '{storePath}'. Run from the repository root: dotnet run examples/relate/inspect-demo.cs");
    return 1;
}

using var db = RelateDatabase.Open(storePath);
using var session = db.OpenSession();

Console.WriteLine($"=== Opened Persistent Single-File RelateDB Store: {Path.GetFullPath(storePath)} ({new FileInfo(storePath).Length:N0} bytes) ===\n");

if (args.Length > 0)
{
    var custom = session.Run(args[0]);
    foreach (var row in custom)
    {
        Console.WriteLine(string.Join(" | ", custom.Keys.Select(k => $"{k}={row[k]}")));
    }
    return 0;
}

Console.WriteLine("1. Node Ontology Counts:");
foreach (var row in session.Run("MATCH (n) UNWIND labels(n) AS label RETURN label, count(*) AS count ORDER BY count DESC"))
{
    Console.WriteLine($"   :{row["label"],-15} {row["count"]}");
}

Console.WriteLine("\n2. Connected Context (Plaud Voice Recording -> Calendar Meeting -> Series, Topics & Assigned Action):");
var connected = session.Run("""
    MATCH (rec:Recording)-[:RECORDING_OF]->(m:Meeting)-[:INSTANCE_OF]->(s:MeetingSeries)
    OPTIONAL MATCH (sp:Person)-[:SPOKE_IN]->(rec)
    OPTIONAL MATCH (rec)-[:COVERS_TOPIC]->(t:Topic)
    OPTIONAL MATCH (rec)-[:PRODUCED_ACTION]->(a:ActionItem)-[:ASSIGNED_TO]->(owner:Person)
    RETURN m.title AS meeting, s.title AS series, rec.summary AS summary,
           collect(DISTINCT sp.name) AS speakers,
           collect(DISTINCT t.name) AS topics,
           a.text AS action, owner.name AS assignee
    """);
foreach (var row in connected)
{
    Console.WriteLine($"   Meeting : {row["meeting"]} ({row["series"]})");
    Console.WriteLine($"   Summary : {row["summary"]}");
    Console.WriteLine($"   Action  : {row["action"]} -> Assigned to: {row["assignee"]}");
}

Console.WriteLine("\n3. Auditable Belief Lineage ([:SUPERSEDES] — Active vs. Superseded Owner Preferences):");
var prefs = session.Run("""
    MATCH (p:Preference)
    WHERE NOT ()-[:SUPERSEDES]->(p)
    OPTIONAL MATCH (p)-[:SUPERSEDES]->(old:Preference)
    RETURN p.subject AS subject, p.text AS activePref, old.text AS supersededPref
    """);
foreach (var row in prefs)
{
    Console.WriteLine($"   Topic      : {row["subject"]}");
    Console.WriteLine($"   Active     : {row["activePref"]}");
    Console.WriteLine($"   Superseded : {row["supersededPref"]}");
}

return 0;
