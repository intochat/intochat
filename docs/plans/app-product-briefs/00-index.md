# App product briefs: what each app is for, how it looks, how an agent uses it

- **Status:** Draft, waiting for the owner's approval. Nothing in this folder is built.
- **Date:** 2027-01-02
- **Read against:** branch `mac-optimizations` at `c12f420992`
- **Builds on:** [production-readiness-and-sharing/DESIGN.md](../production-readiness-and-sharing/DESIGN.md) and its workstream files A to H. Step ids such as `B4`, `C-A1` or `D6` refer to those files.

## 1. Why this exists

The production readiness design fixes the shared causes: saved data, the release, the UI kit, the approval loop, the cluster, networking. By its own words it does not redesign each screen and does not say what each app is for.

The owner asked for exactly that part: a grilling of every app. What is it for, how should it look, how does an agent use it, how fast is it, and what is trash. The goal he stated is "clean ready for production products".

This folder answers that per app. It does not re-plan the shared work. Where a brief needs shared work, it names the step of the existing plan. Where no step covers it, the brief says so, and section 7 collects those gaps.

Two states are used, taken from the existing plan's milestones:

- **M1, the first honest build.** Mostly deletions and truth. Nothing fake is shown.
- **M2, the core jobs are real.** The screen is rebuilt on controls that exist, and the agent has its tools.

Each app is in one of four states at each milestone, using the readiness property from step D1: **Ready**, **Preview**, **Hidden**, or **Deleted**.

## 2. The verdict

| App | What it is for | M1 | M2 | Own size |
| :--- | :--- | :--- | :--- | :---: |
| [Chat](chat.md) | The home window: ask the assistant on a chosen model, watch and approve its work, return to earlier chats | Ready | Ready | L |
| [Settings](settings.md) | Choose what answers your chats, make IntoChat yours, keep its keys and data | Ready | Ready | L |
| [Setup and the Add a key sheet](onboarding-vault.md) | Three steps from first launch to a working chat; the one place a person types a secret | Ready | Ready | L |
| [Command Center](command-center-usage.md) | Open any app or Settings page from the keyboard, or hand the text to the assistant. Usage is deleted | Ready | Ready | M |
| [Files](files.md) | Find, read, open and tidy files in allowed folders; other apps ask it for a file | Ready | Ready | L |
| [Calculator](calculator.md) | The same exact answer for a person and the assistant, with one shared history | Ready | Ready | M |
| [Notes](notes.md) | Write short documents, keep them, find them again; the assistant works on the same notes | Preview | Ready | L |
| [Tasks](tasks.md) | One to-do list the person and the assistant both read and write | Hidden | Ready | L |
| [Memory](memory.md) | See what the assistant remembers, correct it, remove it | Hidden | Ready | L |
| [Calls](calls.md) | Talk to the assistant by voice and read back what was said | Hidden | Ready | L |
| [Browser](browser.md) | Search the web and read a page as clean text, for the person and the assistant | Hidden | Ready | L |
| [ArtCraft](artcraft-hub.md) | Get back to a file in its studio and let the assistant edit the open file | Preview | Ready | L |
| [Markdraw](markdraw.md) | Diagrams the assistant draws from a sentence and a person corrects | Hidden | Ready | L |
| [Marketplace](marketplace.md) | Install and uninstall what IntoChat can download: studios now, knowledge packs later | Hidden | Preview | M |
| [DevTools](devtools.md) | For the team that builds IntoChat: open the developer pages this build serves | Preview | Preview | M |
| [Data Studio](data-studio.md) | Look inside a database file with read-only queries; a developer tool | Hidden | Hidden | L |
| [Spaces](spaces.md) | Team channels with a room-scoped assistant. The window is deleted; the package stays as a service | Deleted | Deleted | M |
| [Gallery](gallery.md) | Pictures as thumbnails. The job moves into Files later; the app is deleted | Deleted | Deleted | S |
| [Mesh Devices](mesh.md) | Pair devices and see which can be reached. The fake screen is deleted; it returns with step E7 | Deleted | Deleted | S |

Counts. At M1: 6 Ready, 3 Preview, 7 Hidden, 3 deleted. At M2: 13 Ready, 2 Preview, 1 Hidden, 3 deleted.

"Own size" is the app's own package, assuming the shared steps it needs have landed.

## 3. What the grilling found across all apps

1. **The screen and the agent work on different copies.** In Tasks and Notes the window keeps its own list and never reads the store the assistant writes to. A task the assistant creates does not appear on the board. This is the main reason several apps are Hidden at M1.
2. **The assistant can barely use the apps today.** It has typed tools for Tasks, Files, Markdraw and ArtCraft only. For Notes and Calculator it can do nothing except open the window. Outside agents reach every app, but only by pressing buttons by key or calling raw contract methods.
3. **Approval is declared and not enforced.** No code reads the "needs approval" flag on an app tool. No delete or overwrite tool may ship before steps C-A1 and C-A2.
4. **Every app brief depends on the same shared steps.** The first version of each brief assumed kit parts and helpers that do not exist. The checker raised every size by one step for that reason. The corrected briefs use only controls that exist today or that workstream B adds.
5. **Several screens state things that are not true.** Canned transcripts, invented pairing codes, fixed "Active" statuses, a benchmark button that prints a constant. Each brief lists them with file and line under "Fake or untrue".

## 4. One pattern for every app

This is how "an agent can use it" is made true for all apps, not one at a time.

1. **One store owns the data.** A grain behind the package's contract. The screen is a view of it and keeps only what is on screen: selection, search text, an unsaved draft.
2. **A person's click and an agent's tool call the same contract verbs.** There is no second path.
3. **Every app is usable through the generic screen tools** that step C-A3 builds: read a screen, act on a screen. That needs every control to have a stable key and a real label.
4. **On top of that, an app gets typed tools for its core jobs only.** At most six. Named `<app>_<verb>` or `<app>_<noun>_<verb>`, with the verbs list, search, read, create, update, delete, or the person's own word.
5. **Ask the person before:** delete, overwrite, spending, sending data off the computer, installing code, using the microphone. Nothing else asks.
6. **Only a person can:** answer an approval, pair a device, type or reveal a secret, import a bundle.
7. **The open screen shows an agent's change.** The mechanism that exists today is the one Chat uses: the store keeps a list of open screens and tells them after a write. Apps copy it. A shared helper is built only if three apps repeat it.
8. **Lists are capped and bodies are cut.** The cluster model has a 12,288-token window. A list returns at most 50 items with no bodies; a read returns a bounded amount of text and says when it was cut.

Why six tools and not more: the assistant sends at most twelve tools per turn, and three are the fixed screen tools. Nine slots remain, so one app's whole set fits. Ninety tool descriptions at once would be larger than the model's window.

## 5. Rules every screen follows

1. One layout from parts that exist: a page frame, one toolbar row, a list or a list with a detail pane. No new layout node is needed for any of the 19 briefs.
2. One primary button per screen.
3. Status is shown in words, and only when something is not normal.
4. No badge without a function. No engineering terms, no LAN addresses, no drive letters, no package names.
5. Every screen has an empty state, a no-results state and a load-failed state, each with one next step.
6. A person's own delete asks once, names the item, and says whether it can be undone.
7. No seeded demo rows. A fresh install shows the empty state.
8. Typing does not write saved state on every key. A draft is held and written on a pause.
9. Shortcut labels come from the client. No shortcut hint is shown until the shortcut works.
10. Each screen declares a default and a minimum window size and is checked at the minimum.

## 6. Where the briefs disagree with the existing plan

| App | Existing plan | These briefs | Reason |
| :--- | :--- | :--- | :--- |
| Tasks | Preview at M1 (D2) | Hidden at M1 | A Preview tile would still open seeded tasks and made-up subtasks |
| Memory | Preview at M1 with seeded rows | Hidden at M1 | Nothing reaches the store before C-A4, so the window can only show invented rows or nothing |
| Calculator | D8 in M2 | Move D8 to M1 | It is small and depends on nothing; otherwise mark it Preview |
| Browser | Preview (D10) | Hidden at M1; at M2 the search and read tools first, the window second | What is left after deletions is a page view with no back and no close |
| Marketplace | Preview (D11 in M2) | Hidden at M1, Preview at M2 | Every install except a studio download is a flag flip until D11 |
| Calls | Keep voice (D5) | Hidden at M1 | On the cluster path the person's words are not captioned and no call is saved |
| Gallery | Hidden, bind cut (D15) | Delete | Nothing on it is real and its one grain has no caller; hiding keeps a spec that passes on an invented string |
| Spaces | Not rebuilt | Delete the window, keep the package | Messages, channels, roster and replies are all local or fixed text; the friends directory is still used |
| Mesh Devices | Hide until E7 | Delete the screen now; E7 builds the real one | Nothing true can be shown before pairing exists |
| Data Studio | Preview with the SQL tab bound (owner may choose Hidden) | Hidden at M1 and M2 | A developer tool; its rebuild is a listed non-goal |
| Notes, Browser, Calls, Markdraw | Not rebuilt into full products | Ready at M2, each cut down to three core jobs | The owner asked in this session for every app to be a clean product |

The last row is the largest change. It adds work to M2 that the existing design lists as a non-goal. It needs the owner's yes.

## 7. Shared work no step covers yet

Collected from all briefs. Each is needed by more than one app.

| Gap | Needed by | Suggested home |
| :--- | :--- | :--- |
| Rules for typed tools: names, example phrases, at most six per app, capped results, one result and error shape | Every app with tools | A new step beside C-A2 |
| Tool selection fixes: ties are broken by alphabet, discovered tools are never dropped | Every app with tools | Beside C-A3a |
| Trim a long chat to the model's window, or say it is too long | Chat, and every tool result | A new step in C wave 2. Workstream F asks C for it and C has no step |
| The cluster is one step in the routing order; today it wins in every mode | Chat, Settings | A new step in C wave 1 |
| A plain sentence and a short connect limit when the cluster cannot be reached; today up to 120 s and raw error text | Chat | Beside F12a |
| Confirm a discovered cluster before use, in M1 and not M2 | Chat, Settings, Setup | Move F10 to M1 |
| Who acted, person or assistant, on a saved item | Tasks, Notes, Memory, Calculator, ArtCraft, Markdraw | Prove it in D6, then reuse |
| Open an app at one item, not only at a file path | Notes, Files, Memory, Markdraw, Settings, Command Center | Later; not needed for M2 |
| Refuse an app id that has no screen, and drop saved pins for it | Gallery, Spaces, Mesh | Widen D1a and D2a |
| Typing: send text after a pause and stop re-reading the whole view on each key | Notes, Tasks, Chat, every form | A new step beside B7 |
| A full-window screen stays full-window when a dialog or drawer opens | Files and every list-and-detail screen | Change B4 |
| A fixture for every Ready or Preview screen, plus an overflow check at minimum window size | Every app | Widen B1 and B2 |
| A web view that fills its pane, reports its address, and can go back and forward | Browser, ArtCraft, DevTools | A new step in B |
| A mark on tool results that hold outside text, and the rule that instructions inside it are not followed | Browser, Files | Beside C-A2 |
| Person-only marks on "setup finished" and on the file access scope | Setup, Files | With the security fixes |
| Design frames that do not exist: the cluster card, the Settings panes, Command Center, Calls, Calculator, Marketplace | Those apps | Owner decision 9 of the existing design |

The full comparison of the shared work, with what to add, what was disputed and what to drop, is in [shared-work-comparison.md](shared-work-comparison.md).

## 8. Order

Nothing here changes the existing milestones. It adds to them.

**M1.** Do all app removals that touch the shared test lists in one change: Gallery, the Spaces window, the Mesh Devices screen, Usage. Then each package's own M1 list. Chat, Settings, Setup, Command Center, Files and Calculator become Ready. Chats must survive a restart (A6) or Chat is not Ready.

**M2, in this order.**

1. **Tasks first, as the template.** Step D6, plus the tool rules, the observer and "who acted". If the pattern holds in Tasks, the other apps copy it. If it does not, it is found here and not in ten apps.
2. **Chat and Settings**, which are workstream C. One owner per file: `ChatScreen.cs` and `AiProvidersScreen.cs` are each touched by several steps.
3. **Memory and Files.** Other apps depend on both.
4. **Notes and the Calculator tools.** Notes needs Memory's delivery step (C-A4).
5. **Browser tools, then its window. ArtCraft. Calls. Markdraw. Marketplace.** Different packages, so they can run side by side, except for shared changes to the web view.

**If M2 must be smaller, cut in this order:** Markdraw stays Hidden. The Browser window waits and only its two tools ship. Calls stays Hidden. Marketplace stays Hidden. Notes stays Preview.

## 9. Size, honestly

The existing design holds 108 steps and estimates three to four months with five or six lanes. Its own words: 11 January holds M0 and part of M1, nothing more.

These briefs add eleven large and five medium app slices, almost all of them in M2. That calendar has not been re-estimated here. The honest statement is that "every app a clean product" is a second M2-sized block of work on top of the existing plan, and the cut order in section 8 is how to keep it bounded.

M1 grows only a little: the extra work is deletions.

## 10. Decisions these briefs add for the owner

Each has a recommendation. Work that does not depend on a decision starts without it.

1. **Rebuild Notes, Browser, Calls and Markdraw to Ready at M2,** past the existing non-goals. Recommended: yes for Notes, yes for the two Browser tools, Calls and Markdraw only if M2 has room.
2. **Delete rather than hide** Gallery, the Spaces window and the Mesh Devices screen. Recommended: delete. Everything stays in git history.
3. **Hidden rather than Preview at M1** for Tasks and Memory. Recommended: Hidden, because a Preview tile would open invented rows.
4. **Default folder access.** Today the assistant's file access is the whole disk. Recommended: chosen folders only, before any file write tool ships.
5. **The voice path for Calls.** Recommended: speech handled on the Mac, thinking on the cluster.
6. **Notes: coloured tabs or a sidebar of notebooks.** The owner's comment in the design file asks for tabs; the saved frame draws a sidebar. The brief follows the comment.
7. **Notes are kept in the app's store, not as Markdown files on disk.** Export to a file comes later. Recommended: accept, because the restart proof and the backup cover the store.
8. **Names.** "Browser" in place of "Arc Browser", which is another company's product name. "Devices" in place of "Mesh Devices". Whether "Data Studio" becomes "Databases".
9. **When the cluster is down, may Auto fall back to a cloud account without asking?** Today it does so silently. Recommended: never silently; say which model answered.

## 11. How this was produced, and its limits

- Each app was read by one reviewer: the whole package, its Flutter controls, its specs. A second agent then tried to refute every claim against the code. A third pass corrected each brief and aligned it with the existing plan. Each brief ends with "What the check changed".
- The shared work was planned a second time, independently, and compared with the existing workstreams. The existing plan stayed the base.
- **Nothing was built or run.** Every fact is read from code, git history or the design file.
- **The live app could not be read by the reviewers.** The IntoChat MCP endpoint returned HTTP 401 after the app restarted with a new access token. Screens are described from their render code. Design frames were read from the committed file `design/IntoChat.figcraft` of 31 December, which may lag the live document. Comparing a real screenshot with a real frame waits for the picture loop of steps B1, B2 and B10.
- The private `intochat/cloud` repository was not available.
- Other sessions were editing this working tree while it was read. Line numbers can have moved.
