# Sample Persistent RelateDB Store (`demo-memory.rl`)

`demo-memory.rl` is an inspectable, sanitized single-file **RelateDB** (`Ambystech.Relate` `1.1.0`, Cypher 25) graph store demonstrating the exact ontology that IntoChat OS maintains at runtime per sovereign user brain (`~/.intochat/brains/{brain}/relate.rl` locally, and `relate-graphs/{brain}/relate.rl` in Azure Blob Storage / Azurite).

> **Privacy note**: Our live demo ingests a real 6-month corporate archive (**1,075 Google Calendar meetings** + **794 Plaud AI voice recordings** / **448.6 hours** / **90,319 diarized segments**). To protect real collaborator emails and enterprise transcripts, `demo-memory.rl` contains synthetic EMEA commercial operations meetings, voice recordings, episodes, decisions, action items, and superseded owner preferences matching the exact schema produced by `CalendarArchiveSource`, `PlaudArchiveSource`, `EpisodeMemoryPipeline`, and `MemoryGraphOntology`.

## Graph Schema Inside `demo-memory.rl`

- **Nodes**: `:Calendar`, `:MeetingSeries`, `:Meeting`, `:Recording`, `:Memory`, `:Episode`, `:Person`, `:Topic`, `:Highlight`, `:ActionItem`, `:Decision`, `:Preference`
- **Relationships**:
  - `(:Meeting)-[:IN_CALENDAR]->(:Calendar)`
  - `(:Meeting)-[:INSTANCE_OF]->(:MeetingSeries)`
  - `(:Person)-[:ORGANIZED|ATTENDED]->(:Meeting)`
  - `(:Recording)-[:RECORDING_OF]->(:Meeting)` *(±10-minute temporal correlation between Plaud recordings and Calendar events)*
  - `(:Person)-[:SPOKE_IN]->(:Recording)`
  - `(:Recording)-[:COVERS_TOPIC]->(:Topic)`
  - `(:Recording)-[:HAS_HIGHLIGHT]->(:Highlight)`
  - `(:Recording)-[:PRODUCED_ACTION]->(:ActionItem)-[:ASSIGNED_TO]->(:Person)`
  - `(:Memory)-[:MEMORY_OF]->(:Episode)<-[:PARTICIPATED_IN]-(:Person)`
  - `(:Episode)-[:PRODUCED_DECISION]->(:Decision)`
  - `(:Preference)-[:SUPERSEDES]->(:Preference)` and `(:Preference)-[:ABOUT]->(:Topic)` *(auditable belief lineage; active recall queries filter `WHERE NOT ()-[:SUPERSEDES]->(p)`)*

## Inspecting `demo-memory.rl`

You can open `demo-memory.rl` directly with `Ambystech.Relate` (`RelateDatabase.Open("examples/relate/demo-memory.rl")`) or inspect any live brain's graph in IntoChat OS's built-in **RelateDB Studio** at `/relate/` when running the local profile (`dotnet run intochat.cs local`).

Example Cypher 25 queries:

```cypher
// 1. Node label counts
MATCH (n) UNWIND labels(n) AS label
RETURN label, count(*) AS count
ORDER BY count DESC;

// 2. Trace recordings matched to calendar meetings, speakers, topics, and assigned actions
MATCH (rec:Recording)-[:RECORDING_OF]->(m:Meeting)-[:INSTANCE_OF]->(s:MeetingSeries)
OPTIONAL MATCH (sp:Person)-[:SPOKE_IN]->(rec)
OPTIONAL MATCH (rec)-[:COVERS_TOPIC]->(t:Topic)
OPTIONAL MATCH (rec)-[:PRODUCED_ACTION]->(a:ActionItem)-[:ASSIGNED_TO]->(owner:Person)
RETURN m.title AS meeting, s.title AS series, rec.summary AS summary,
       collect(DISTINCT sp.name) AS speakers,
       collect(DISTINCT t.name) AS topics,
       collect(DISTINCT a.text) AS actions;

// 3. Active vs. superseded owner preferences
MATCH (p:Preference)
WHERE NOT ()-[:SUPERSEDES]->(p)
OPTIONAL MATCH (p)-[:SUPERSEDES]->(old:Preference)
RETURN p.subject AS subject, p.text AS activePreference, old.text AS supersededPreference;
```
