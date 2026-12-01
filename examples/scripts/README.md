# Scripts

A script is a small C# file that runs outside the brain, as a client of it. It waits for signals with `await foreach` (`Brain.On<T>()`) and calls neurons and agents (`Brain.Get<T>(key)`). You run it yourself with `dotnet run`.

| Script | Manifest | What it does |
|---|---|---|
| `write-poems.cs` | `write-poems.manifest.json` | When a task whose title mentions "poem" is created, an agent writes four lines and the script saves them as a text file. |
| `review-pull-requests.cs` | `review-pull-requests.manifest.json` | When a pull request opens or gets a new push, an agent reviews the diff and the script posts the review on the pull request. |
| `scrum-master.cs` | `scrum-master.manifest.json` | Syncs Linear issues, comments, and `[:BLOCKS]` relations into RelateDB (Cypher 25) and answers voice/chat sprint and blocker questions with Linear MCP tools. |

## Skill manifests (`*.manifest.json`) & Hosted Scripts (`IScriptHost`)

Each reference script ships alongside a `*.manifest.json` descriptor (`SkillManifest`) declaring its `name`, `title`, `summary`, `entryScript`, least-privilege `allowedContracts`, `subscribedSignals`, and `version`.
You can still run any `examples/scripts/*.cs` file directly with `dotnet run`, or deploy and manage a named script skill inside the brain's sandboxed `IScriptHost` (`workspace.scripts` / `scripts/main`) using its `SkillManifest` and C# source — where it runs in an unloadable `AssemblyLoadContext`, holds its `script.<name>` synapse in `IDebuggerReads.Topology()`, and can be started and stopped from Creator.

## What a script can count on

- **Nothing is missed.** The brain keeps each script's position: the last event it finished. When the script stops and starts again, it continues from there, including events that happened while it was stopped. The brain keeps the history the script has not read yet while the script runs, even when no event comes for weeks, and for up to the stale-cursor age after it stops (seven days by default, `StaleCursorAfter`). A script that was stopped for longer can find that history trimmed: it is then refused with `DataLoss` and stops.
- **An event can come twice.** An event counts as finished when the loop asks for the next one. If the script crashes in the middle, it gets the same event again on its next start.
- **Effects happen once when they are keyed by the event.**
  - `write-poems.cs` names its file after the event's id and skips it if the file is already there.
  - `review-pull-requests.cs` marks each review with the head commit and skips a head whose mark is already on the pull request.
  - The agent call (`IAgentAsk`) is keyed the same way, so asking again returns the answer it already gave.
- **A new script starts at the present.** The first time a script connects, it begins at the brain's newest event, not at the brain's history.
- **Approval.** A script hears only from neurons it is approved to call, and calls only what it is approved for.

## Run one

1. **Start your brain** from this repository, for example `dotnet run intochat.cs headless`.
2. **Connect to your local brain.** When `INTOCHAT_PRESENCE` is unset, `Brain` and the CLI automatically discover the local presence file the way the kernel does: `IntoChatOS__Security__PresenceTokenFile`, then `run/presence` under `IntoChatOS__Home`, then `%USERPROFILE%\.intochat\run\presence` / `~/.intochat/run/presence`. A presence token, discovered or set in `INTOCHAT_PRESENCE`, goes to a loopback kernel only; a remote install takes `INTOCHAT_BASIC` or `INTOCHAT_SESSION`. `Brain` and the CLI default to `http://localhost:5080` and brain `owner`. You can still override them explicitly with `INTOCHAT_PRESENCE`, `INTOCHAT_BASE`, and `INTOCHAT_BRAIN`:
   ```
   $b=[IO.File]::ReadAllBytes("$env:USERPROFILE\.intochat\run\presence")
   $env:INTOCHAT_PRESENCE=[Convert]::ToBase64String($b).TrimEnd('=').Replace('+','-').Replace('/','_')
   $env:INTOCHAT_BASE="http://localhost:5080"; $env:INTOCHAT_BRAIN="owner"
   ```
   The presence file is under your kernel's home (`~/.intochat` unless you set another).
3. **Approve it.** Grant the script, as `app:script.<name>`, the neurons it uses. Each grant is one request:
   ```
   function Approve($script, $targets) { foreach ($t in $targets) {
     Invoke-RestMethod -Method Post -Uri "$env:INTOCHAT_BASE/brains/$env:INTOCHAT_BRAIN/grants" -Headers @{ "X-IntoChat-Presence" = $env:INTOCHAT_PRESENCE } `
       -ContentType "application/json" -Body (@{ owner="brain:$env:INTOCHAT_BRAIN"; grantee="app:script.$script"; target=$t; scope="run" } | ConvertTo-Json) } }
   ```
   - `write-poems.cs`:
     ```
     Approve poems "script.cursor/owner/poems","tasks/owner/*","ai.ask/owner/*"
     ```
     These are its position, the task board, and the agent.
   - `review-pull-requests.cs`:
     ```
     Approve pr-review "script.cursor/owner/pr-review","github/owner/connection/github/main","ai.ask/owner/*","policies/owner/default"
     ```
     These are its position, your GitHub repository connection, the agent, and the brain's policies. Posting a review asks the `github.review.submit` policy as the script. A script cannot retire a policy, and a new rule still needs your confirmation.
   - `scrum-master.cs`:
     ```
     Approve scrum-master "script.cursor/owner/scrum-master","linear/owner/connection/linear/main","relate.graph/owner/default","conversation/owner/*","ai.ask/owner/*"
     ```
     These are its position, your Linear workspace connection, the embedded RelateDB graph neuron, conversations, and the agent.
4. **Run it**, for example `dotnet run examples/scripts/write-poems.cs -- C:\poems`.

### For `review-pull-requests.cs`

- **Connect your repository** in Settings under GitHub first. The script assumes the connection id `main`; change its `Repository` line if yours differs.
- **Choose the model.** The review model is DeepSeek through OpenRouter by default, so set the OpenRouter key in Settings under Connections & keys. Or set `REVIEW_MODEL` to another model id, or to an empty value for your brain's default model.
- **PR timing.** On your own computer, GitHub cannot send webhooks to `localhost`. New pull requests reach the brain through the connection's 60-second check.

## Known limits

- **Duplicate reviews are still possible in three cases.** GitHub has no idempotency key for reviews, so one can appear twice:
  - a review sent just before a crash is stored by GitHub only after the restarted script has checked;
  - someone edits the mark out of a review;
  - two copies of the same script run at once.
- **Very busy pull requests are skipped.** The reviews list is read for up to 30 pages of 100. On a pull request with more reviews than that, the script does not post.
- **A model call cut off by a kernel restart is made again.** The file or review still appears once.
- **Hosted scripts run inside an unloadable `AssemblyLoadContext` (`IScriptHost`).** External `dotnet run` scripts remain supported for local/filesystem workflows.
