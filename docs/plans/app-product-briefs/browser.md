# Browser

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Today this is a mock-up under another company's product name (Arc). Besides one real page view, the screen holds three demo tabs, Space chips that filter nothing, a Reader button that only changes its own label and a Summarize button that prints a fixed sentence. Web search has no provider and always fails, the reader returns raw HTML and fails on every redirect, and the assistant has no tool for either. SkyDive, the feature where the agent drives a browser, is a stub that returns a 1x1 picture. After the fake parts are deleted, what is left has no back, no close and a stale address, so hide it first and bring it back small and real.

## What it is for

Browser gives the person and the assistant the web: search it, read a page as clean text, and look at the pages either of them opened. It is a reading window next to chat, not a replacement for Safari.

**Closest known product:** Safari's Reader view with a short tab list. AI-native part: the assistant searches and reads with the same verbs the window uses, after the person allows each request, and a page it opens shows up in the same tab list.

**The jobs it must do for real:**

1. Search the web and get a short list of results: title, address, one line of text. Same verb for the assistant's tool and the window's address field.
2. Read one page as clean text, so the assistant can answer from it and the person can read it without clutter.
3. Keep a short list of open pages and show one at a time in a page view that fills the window.

**Why these states:** M1: deletion removes every fake part, but what is left is a page view with no back, no close and a stale address in a fixed 460-high box. Deleting cannot fix that, so the tile is hidden with one attribute value. M2: search and read ship first as real tools; the window comes back, marked Ready, only when the page view fills the pane, follows the page and can go back. Until that lands the tile stays Hidden. No half-window is shown as Preview.

## What is real and what is fake today

**Real**

- Address guard rejects non-http(s) schemes, localhost, .local, .internal and private or reserved IP literals (BrowserPolicy.cs:20-62).
- WebReader fetches a public address through the vetted client (WebSearchAndReader.cs:48-55). The client checks the resolved address at connect time (Egress.cs:10-20).
- macOS page view loads an address, reports load errors and sends new-window links to the system browser (MacWebViewPlugin.swift:69-73, 153-174).
- Windows page view loads an address in WebView2 with pop-ups denied (ic_web_viewport_io.dart:141-150).
- Open Tab appends a tab and selects it; selecting a tab swaps the address shown. Both are written to the screen grain's state (BrowserScreen.cs:201-203, 209-223).
- Copy URL and Reload in the page view header work (ic_web_viewport.dart:86-101).
- A redirect helper with a check on every hop already exists: Egress.Follow (Egress.cs:102-128). The reader does not use it yet.
- A screen change reaches open windows already: Show writes state and notifies the view observers (Screen.cs:355-405).
- The package is compiled into the Kernel (IntoChat.Kernel.csproj:124). An outside agent on the MCP endpoint can list and read this screen (KernelFullSystemDurabilityFacts.cs:46-63).
- SearXNG's shipped settings turn the JSON format on (software/searxng/searxng/settings.yml:12-14) and the dev AppHost can start the container (AspireSoftwareProjector.cs:385-406).

**Fake or untrue**

- Web search has no provider. IWebSearchProvider has no implementation (only WebSearchAndReader.cs:7), so SearchAsync always throws (WebSearchAndReader.cs:39-41).
- The AppHost writes Provider and SearxngUrl for this package (AspireSoftwareProjector.cs:33-37, 413-416). BrowserOptions has neither field (BrowserSoftware.cs:17-23). Nothing reads them.
- Reader returns the raw response body in a field named MarkdownContent and uses the host name as the title (WebSearchAndReader.cs:54-55).
- Reader fails on every redirect: the client does not follow them (Egress.cs:19) and the code requires a success status (WebSearchAndReader.cs:53).
- Summarize Page writes a fixed sentence, 'SSRF-verified, 0 private-IP redirects' (BrowserScreen.cs:242). No page is read and no model is called.
- Reader Mode only flips a flag and the button label (BrowserScreen.cs:163, 229-231). Space chips set a value that never filters the tab list (118-125, 140-151).
- Three demo tabs, three pinned buttons tied to them and two default addresses ship as content (BrowserScreen.cs:32-33, 87-92, 127-134). An empty address opens intochat.ai (213).
- Split view's second pane is one fixed address with no control to change it (BrowserScreen.cs:33, 166-171).
- No back, forward or close tab. A link clicked inside the page is never reported, so the tab row and header keep the old address (MacWebViewPlugin.swift:86-144; ic_web_viewport.dart:79-84).
- Badges 'SSRF-Safe Reader' and 'SkyDive Fail-Closed' sit under a page view whose address no guard checks (BrowserScreen.cs:168-171, 181).
- SkyDive: the driver returns a 1x1 PNG and Approve only flips a flag (SkyDiveSession.cs:12-32, 78-93). No Playwright package is referenced, though the description claims it (csproj:5, 16-32).
- Settings rows: Max Search Results and the Brave key have no reader; the Tavily secret and host have no provider (BrowserScreen.cs:254-255; BrowserSoftware.cs:50-55).
- The spec passes by finding the canned text 'Grounded summary' (BrowserSteps.cs:155).
- On Linux the page view is an error card; in the Flutter web build it is an iframe (ic_web_viewport_io.dart:24-30; ic_web_viewport_web.dart:29-35).
- Pop-out on the page view sends the tab title as an app id (ic_view_host.dart:587-595; BrowserScreen.cs:168).

## Design frame against the real screen

- How read: the frame from the committed file design/IntoChat.figcraft (document.json, read in memory). The code from source. The running app and the live FigCraft document were not read.
- Page 4757 is named '18 · App · Calls (5 States), Arc Browser (4 States), Smart Gallery & Markdraw'. It holds two Browser frames only: 12099 Single View and 12106 Split View, both 1240x720.
- Frame: the address sits in a 52-high top bar (node 12130). Code: the address box sits in the sidebar (BrowserScreen.cs:135).
- Frame top bar has one button, Split View (12132). Code has Single/Split tabs, Reader Mode and Page Companion (BrowserScreen.cs:153-164) plus '+ Open Tab' (136).
- Frame split view: the right pane is the Assistant Page Companion (12162). Code: the right pane is a second web page and the companion is a panel below (BrowserScreen.cs:166-186).
- Frame: 2 Space pills, Work and Research (12115-12118). Code: 3 chips (BrowserScreen.cs:121-123). Frame pins are icon tiles github, linear, gdrive (12120-12122); code pins are text buttons (130-132).
- Frame tab rows: title only, 212x32 (12124-12129). Code rows add the full address and a Space badge (BrowserScreen.cs:143-150).
- Frame sidebar is 236 wide under a drawn Win32 title bar (12100, 12113). Code sidebar is 260 (BrowserScreen.cs:194); the window default is 1240x780 (window_spec.dart:50-57).
- Frame page area is an empty 972x592 box (12135) with no back, forward or reload. Code draws its own bordered header with address, Copy and Reload, 460 high (ic_web_viewport.dart:53-107).
- Frame has no badges and no summary text. Code shows both (BrowserScreen.cs:181-183).
- App tile frames named 'AppT_Browser' exist at 32669 and 32839. Frame and code both say 'Arc'. No frame shows loading, empty, error or the M2 layout.

## Target screen at M2

```text
Browser window (Studio role: 1240x780, minimum 860x560). Root: SplitPane.
+----------------------+---------------------------------------------------+
| Tab list (leading)   | Toolbar: one Row in DockPanel.Top                 |
|                      | [<] [>] [Reload] [ Search or enter address    ]   |
| [ New tab ]          |                   [Reader] [Copy link] [Open out] |
|                      |---------------------------------------------------|
| > Orleans overview  x| Content: DockPanel.Center                         |
|   learn.microsoft.com|                                                   |
|   Flutter releases  x|  Page view fills the pane. No card, no own header.|
|   docs.flutter.dev   |                                                   |
|                      |  Reader on: clean text as Markdown (Editorial).   |
|                      |                                                   |
|                      |  Words typed instead of an address:               |
|                      |    result rows: title, site, one line of text.    |
|                      |    Click a row and it opens as a tab.             |
+----------------------+---------------------------------------------------+
Empty:  EmptyState "No tabs open" / "Search or enter an address."
Error:  Banner "This page didn't load. Your tabs are unchanged." [Try again]
Setup:  Banner "Web search isn't set up. Nothing was sent." [Open Settings]
Linux:  "This page can't be shown in this window." [Reader] [Open out]
```

- Root stays a SplitPane. The host treats it as a full-window root (neuron_window_screen.dart:227-234), so B4's page cap and padding do not apply. That is right for a page view.
- Right side is a DockPanel: Top is one Row, Center is the Viewport. DockPanel is a full-window node, so the split pane does not wrap it in a scroll view (ic_view_host.dart:59-66, 219-220).
- Toolbar row, left to right: IconButtons Back, Forward, Reload; SearchBox address field; Reader toggle; Copy link (Copy intent exists, Actions.cs:21-27); Open in default browser.
- Tab rows are ListItems: page title, site name as subtitle, a close action through OnTrailingAction (Display.cs:60-75). No address line, no badge.
- One primary button: New tab, above the list. It clears and focuses the address field.
- Search results are plain ListItem rows in the content pane, 10 at most. They replace the page view until a row is opened.
- States use what exists: EmptyState (Display.cs:31) and Banner with one action (Display.cs:152-159). 'Open Settings' uses the OpenSettings intent (Actions.cs:21-27).
- No AI button and no model picker here. The person asks in chat; chat uses browser_search, browser_read and the tab tools.
- One live page view. Switching tabs loads that tab's address again; scroll position and typed form input on the old tab are lost. Fine for reading, not for daily browsing.
- Control keys keep the repo's pattern so screen_read returns stable names: search:browser-address, btn:browser-back, btn:browser-new-tab, tab:{id} (today: BrowserScreen.cs:135-136, 144).
- Fill height and the header-less look come from the shared web view item. DevTools and the chat app card keep today's boxed look (DevToolsScreen.cs:310; ic_inline_app_card.dart:106).
- Sidebar width 260 and the window sizes are today's values (BrowserScreen.cs:194; window_spec.dart:50-57). No new raw sizes; colours and type come from tokens only.

## Changes a person will notice

- Move the address field from the sidebar (BrowserScreen.cs:135) into the toolbar row. Enter opens an address or runs a search. Today only the '+ Open Tab' button acts.
- Typing an address loads it in the selected tab. Today every commit adds a new tab and no tab can be closed (BrowserScreen.cs:209-223).
- Add close on each tab row, and Back, Forward, Reload in the toolbar. Back and Forward need the shared web view item; a C# screen cannot reach the native view today.
- Tab title is the real page title, reported by the page view after load. Today it is the host name (BrowserScreen.cs:216).
- One primary action: New tab. Today '+ Open Tab' and 'Summarize Page' are both primary, and Reader turns primary when on (BrowserScreen.cs:136, 163, 183).
- A fresh install shows 'No tabs open', not three demo tabs.
- The person may open any http(s) address, local ones included; D10 keeps the guard off the person's typing. An address from the assistant passes the guard first (BrowserPolicy.cs:20-42).
- The page view fills the pane. Drop the boxed card and the fixed 460 height for this screen only (ic_web_viewport.dart:53-58, 106-107).
- Where the page view cannot run (Linux), say so in plain words and offer Reader and 'Open in default browser'.
- Closing a tab by the person's own click does not ask. A tab is cheap to open again.

**Wording**

- 'Arc Browser' -> 'Browser' (BrowserScreen.cs:82, 105, 189)
- 'Arc Spaces', 'PINNED', 'TODAY' -> removed (BrowserScreen.cs:117, 126, 137)
- '+ Open Tab' -> 'New tab' (BrowserScreen.cs:136)
- 'Address / Search' with placeholder 'https://...' -> placeholder 'Search or enter address' (BrowserScreen.cs:135)
- 'Reader ON' / 'Reader Mode' -> 'Reader' (BrowserScreen.cs:163)
- 'Hide Companion', 'Page Companion', 'Assistant Page Companion', 'Summarize Page' -> removed (BrowserScreen.cs:164, 183, 185)
- 'SSRF-Safe Reader', 'SkyDive Fail-Closed', 'Ready to summarize ... zero raw credential leakage.' -> removed (BrowserScreen.cs:181-182)
- Settings section 'Arc Browser & SkyDive' -> removed at M1; 'Web search' at M2 (BrowserScreen.cs:250)
- 'Brave Search API Key' / 'Stored in Ring-0 PIN-Vault.' -> 'Brave Search key' / 'Kept in your Vault.' (BrowserScreen.cs:255; C-S1 names it Vault)
- 'Max Search Results' / 'Maximum results returned per private search query.' -> removed (BrowserScreen.cs:254)
- 'Embedded WebView is not supported on linux.' -> 'This page can't be shown in this window.' with 'Open in default browser' (ic_web_viewport_io.dart:24-30)
- 'Could not open {title}' / 'Couldn't open ... try again.' -> 'This page didn't load. Your tabs are unchanged.' with 'Try again' (ic_web_viewport_io.dart:86-94)
- 'All configured external web search providers failed for query ...' -> 'Web search isn't set up. Nothing was sent.' with 'Open Settings' (WebSearchAndReader.cs:39-41)
- Package text 'Private web search, SSRF-safe Markdown reader ... SkyDive co-browsing.' -> M1 'Opens web pages.'; M2 'Search the web and read pages.' (BrowserSoftware.cs:45; csproj:5)
- Bundle text 'Arc-style vertical sidebar browser with Spaces ...' -> same two lines as the package text; 'Open Arc Browser.' -> 'Open Browser.' (BrowserScreen.cs:102, 105)

## How an agent uses it

**Today**

- The built-in Assistant has no tool for this app: the package registers no tool contributor (BrowserSoftware.cs:61-71), and the Assistant cannot read or act on screens yet (DESIGN.md:35).
- An outside agent on the MCP endpoint can list and read this screen today, and the same endpoint has screen_act (KernelFullSystemDurabilityFacts.cs:46-67). Acting here gives demo tabs or the canned summary.
- IWebSearch and IWebReader exist as contracts (IBrowser.cs:68-86). Search always throws; read returns raw HTML. Whether an agent may call them directly was not traced.
- No guard on a tab opened through the screen: an agent that fills the address field makes the person's page view load that address (BrowserScreen.cs:168-171, 209-223).
- The Assistant's window_open tool can open the Browser window by app id (CapabilityRoutingContextProvider.cs:370-432). It cannot open it at an address.
- The assistant spec names browser_open_tab and browser_close_tab only as made-up distractors, not real tools (SemanticToolBeltSteps.cs:60-61).

**Target tools**

- browser_search(query, limit 1-10, default 5) -> {kind:'browser.list', query, items:[{title,url,site,snippet}]}. Asks first: the search words leave the computer. The card shows the words.
- browser_read(url, maxChars, cursor) -> {kind:'browser.page', url, title, text, truncated, nextCursor}, marked as web content. Asks first: a request leaves the computer. The card shows the address.
- browser_tab_list() -> {kind:'browser.tab_list', items:[{id,title,url,site}]}. No approval. At most 50 tabs. No page text.
- browser_tab_create(url) -> {kind:'browser.tab', id, title, url}. Asks first: the page view will load an outside address. Public addresses only. Does not open or focus the window.

**Example**

Person in chat: "What changed in the latest Flutter release? Keep the source open for me."
1. browser_search({query:"Flutter latest stable release notes", limit:5}). Chat shows a card with the search words. The person picks Allow once.
2. browser_read({url:"https://docs.flutter.dev/release/release-notes", maxChars:8000}). The card shows the address. Allow once.
3. browser_tab_create({url: the same address}). The card shows the address. Allow once. An open Browser window shows the new tab row at once; a closed window stays closed.
4. The assistant answers in chat and names the source address. The person says "show me"; the existing window_open({appId:"browser"}) opens the window on that tab.

## Speed and load

- Address typing: send on Enter only. Today every keystroke sends a signal and Show writes grain state (BrowserScreen.cs:135, 205-207; Screen.cs:355-373).
- Stop rebuilding the native page view when the address changes. The widget key includes the address (ic_web_viewport.dart:108-109) though both native views accept loadUrl (ic_web_viewport_io.dart:53-58, 134-139).
- Reader: cap the download, check the content type before reading the body, apply RequestTimeout. Today the whole body is read as one string and the timeout is unused (WebSearchAndReader.cs:52-54; BrowserSoftware.cs:22).
- browser_read returns text in pieces (maxChars, cursor) with a low default. The cluster model takes 12288 tokens in all (eng/spark/docker-compose.pgx1.yml:91).
- Reader text shown in the window stays far below the 2 MiB view limit (ScreenViewCodec.cs:16): show the first part and a 'Show more' row.
- Keep the results of the current search in screen state, so a re-render does not call the search service again.
- One live page view. Do not keep hidden web views alive for other tabs.
- Search and read stay in their own grains (IBrowser.cs:68-86), apart from the tab list, so a slow page fetch never holds up opening or closing a tab.

## Work

**For M1**

1. D2: declare Stage = Hidden on the screen (BrowserScreen.cs:82), not Preview. Take 'browser' out of D2's list test and the E2E app list (KernelFullSystemDurabilityFacts.cs:10-16) in D's one edit.
2. Delete SkyDive whole: SkyDiveSession.cs, its contract types (IBrowser.cs:41-66, 88-106), its registration and capability (BrowserSoftware.cs:41, 49, 65) and its spec scenario.
3. In the same change re-point ContractsAssembly to typeof(IWebSearch).Assembly (BrowserSoftware.cs:42). Without it the package does not compile.
4. Delete the fake screen parts: demo tabs, Space chips, pinned buttons, Split view, Reader toggle, companion panel, canned summary, badges (BrowserScreen.cs:87-92, 117-134, 153-170, 174-186, 225-243).
5. Delete the whole Settings section 'Arc Browser & SkyDive' (BrowserScreen.cs:246-258; BrowserSoftware.cs:70). Neither row has a reader, and Settings is visible at M1 even with the tile hidden.
6. Delete Tavily and the unread MaxSearchResults option (BrowserSoftware.cs:19-20, 28-30, 53, 55; WebOptions.cs:9-10, 17-18). Drop the two Tavily asserts (Wave1SdkSecretsAndHttpFacts.cs:95, 97).
7. Name and descriptions, part of D4: 'Arc Browser' becomes 'Browser' (BrowserScreen.cs:82, 105, 189); true text at BrowserScreen.cs:102, BrowserSoftware.cs:45, csproj:5, browser.feature:1.
8. Replace the spec that passes on 'Grounded summary' (BrowserSteps.cs:119-159) with one that opens a tab and finds its row in the view. Keep scenario 1 (browser.feature:3-8); it is true.
9. Old saved state: on activation drop stored demo tabs by their three seed ids (BrowserScreen.cs:89-91) when the address is unchanged. Keep the removed state field ids reserved.
10. Keep for M2: IWebSearch, IWebReader, the address guard and the 'browser.public' client. Nothing on screen or on the tool belt calls them, so nothing fake is shown.
11. Two Dart leftovers: the comment 'Arc Browser' (ic_web_viewport.dart:14) and the fixture heading 'Arc Spaces' (ui/test/slice10_apps_v5_test.dart:84).

**For M2**

1. Options: add Provider and SearxngUrl to BrowserOptions so the keys the AppHost already writes are read (BrowserSoftware.cs:17-23; AspireSoftwareProjector.cs:33-37, 413-416).
2. Brave provider: first IWebSearchProvider class (WebSearchAndReader.cs:7-12) on a named client that sends the key from slot provider:brave (pattern: Wave1SdkSecretsAndHttpFacts.cs:38-43).
3. SearXNG provider: second class on a second client that may reach loopback and private addresses. 'browser.public' cannot (BrowserSoftware.cs:66; EgressPolicy.cs:68-78).
4. Reader (WebSearchAndReader.cs:45-56): follow redirects with Egress.Follow and the guard on every hop (Egress.cs:102-128). Add a size cap, a content-type check and RequestTimeout.
5. Clean text: turn HTML into plain text with the page's own title. Half-day spike first: the step must pass the Native AOT publish with no suppressions. No parser is referenced today.
6. New Internal/BrowserToolContributor.cs with browser_search and browser_read, registered like Tasks (TasksSoftware.cs:56). Both set RequiresApproval. Results are marked as web content.
7. Settings rows 'Web search', added through C's pane structure: provider choice, Brave key as a secret field, SearXNG address with the person-only mark (C-S1).
8. Typed verbs on the screen contract (IBrowser.cs:108-109): list tabs, open tab, close tab. The [On] handlers and the tab tools call the same methods. Tab ids come from the grain, not 'tab-N'.
9. Rebuild BrowserScreen.cs from controls that exist: SplitPane root, ListItem tab rows with a close action, DockPanel with one toolbar Row on top and the Viewport in the centre.
10. Address field becomes a SearchBox that sends on Enter (Inputs.cs:243): an address loads in the selected tab; words run IWebSearch and list results in the content pane.
11. Reader toggle shows IWebReader text as Markdown(Editorial) (Display.cs:29) in place of the page view. States: EmptyState 'No tabs open'; Banner for a failed page and for 'not set up'.
12. Use the shared web view item (new, see needs_new_shared_work): fill height, no own header, address and title reports, back, forward, reload. Tab address and title follow the reports.
13. Add browser_tab_list and browser_tab_create. The contributor runs the address guard (BrowserPolicy.cs:20-42) before it calls the open-tab verb.
14. Put 'browser' on the Assistant's screen tool list (C-A3b, C-A3c) so close, reload and Reader work through screen_act on the named controls.
15. Set Stage = Ready and a free Dock value (B8). Put 'browser' back in the E2E list and change its no-emptyState check (KernelFullSystemDurabilityFacts.cs:63). Add the B1 fixture and B2 goldens.
16. Specs: search on a stubbed handler; read with redirects, a private hop and an oversized body; a tool-opened tab reaches a subscribed view; an approval card appears before any request.

**Later**

- The assistant drives pages (the SkyDive idea): click, type, fill forms. Memory holds a 2026-12-20 decision that Computer Use comes after GoLive. Build it on a real driver or not at all.
- Read text from the live page view, for pages that need sign-in or scripts. browser_read is a plain fetch from the kernel and sees neither.
- 'Allow for this chat' for web requests (C-A1a, the owner's choice), so a research turn does not show one card per search and per page.
- 'Opened by Assistant' mark on tab rows, once the shared who-acted piece exists.
- Several live pages at once, history, bookmarks, downloads, find in page, split view. Not needed for the three jobs.
- Embedded page view on Linux (B-ui-kit lists it as not in scope) and a better one in the Flutter web build, where it is an iframe.
- Keyboard shortcuts while the page has focus (address, new tab, close tab). The native web view takes keys first; that needs key forwarding in Swift and on Windows.
- A search service the product starts by itself, for example SearXNG on a Spark. That would be new work in workstream F.

## What gets deleted

**Safe to delete in M1**

- Internal/SkyDiveSession.cs, whole file, with BrowserSoftware.cs:41 (its type), :49 ('skydive@1'), :65 (driver). No user outside the package; the other 'SkyDive' hit is the calls cloud client (CallsApplication.cs:530).
- SkyDive records (IBrowser.cs:41-66). Used only by SkyDiveSession.cs and the SkyDive spec. Deleted with browser.feature:10-16 and BrowserSteps.cs:22, 78-117.
- Sdk.Storage project reference (csproj:24) and the fake store in the spec (BrowserSteps.cs:4, 35). Only SkyDive uses them (SkyDiveSession.cs:2, 38).
- Demo content: DefaultTabs (BrowserScreen.cs:87-92), default addresses and default tab id (28, 32-33), fallback https://intochat.ai (213). No user outside the package.
- Space chips, pinned buttons, Split view, Reader toggle, companion panel, badges (BrowserScreen.cs:117-134, 153-170, 174-186), their signals (51-52, 63-73) and handlers (197-199, 225-243). The single Viewport stays.
- Spec scenario 3 (browser.feature:18-21; BrowserSteps.cs:119-159). It asserts 'Grounded summary' and the second viewport. Deleted with the item above and replaced by a tab spec.
- BrowserSettingsContributor (BrowserScreen.cs:246-258) and its registration (BrowserSoftware.cs:70). Repo search found no reader of MaxSearchResults or of the Brave row.
- BrowserOptions.MaxSearchResults and its validator clause (BrowserSoftware.cs:19-20, 28-30). Read by nothing; the search verb takes its own limit (WebSearchAndReader.cs:20).
- Tavily secret and host (BrowserSoftware.cs:53, 55). No provider code. Deleted with the asserts at Wave1SdkSecretsAndHttpFacts.cs:95, 97; rename that test (:91).
- Enum values Tavily and Native (WebOptions.cs:9-10) and plain-text key fields BraveApiKey, TavilyApiKey (WebOptions.cs:17-18). No user in software, sdk, os, tests, ui or tools.
- Telemetry tag 'space' on the tab counter (BrowserScreen.cs:217). Dead once Space chips go. The counter itself stays.

**Delete only together with its replacement**

- ISkyDiveSession (IBrowser.cs:88-106): only with BrowserSoftware.cs:42 re-pointed to typeof(IWebSearch).Assembly. That line uses it as the ContractsAssembly.
- Hiding the screen and deleting demo tabs: only with 'browser' taken out of the E2E list. That test needs browser in screen_list and no emptyState (KernelFullSystemDurabilityFacts.cs:53, 63).
- SearchProvider.Free (WebOptions.cs:6, 15): only with AIDeployment.cs:157, 161 changed, so the AppHost stops writing Provider=Free (AspireSoftwareProjector.cs:413).
- Brave secret slot and host (BrowserSoftware.cs:52, 55): D10 deletes them. Keep them; M2 uses them. If deleted anyway, Wave1SdkSecretsAndHttpFacts.cs:94, 96 go in the same change.
- Page view header strip, 'Endpoint:' branch and fixed 460 height (ic_web_viewport.dart:53-138): do not delete. DevTools and the chat app card use them. Add a fill, header-less mode beside them.
- Viewport node: add new fields at the end with defaults. UiKitV5NodeRoundTripFacts.cs:57 builds it with positional arguments and figcraft.connect.json:514-520 maps it.
- WebSearchUnavailableException (IBrowser.cs:17-33): keep until M2 maps 'no provider' to the shared error code. WebSearchAndReader.cs:39 throws it; BrowserSteps.cs:47, 56 assert it.
- Tab counter BrowserTabsOpened (sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:124): keep, it counts real opens. Its assert (BrowserSteps.cs:128-156) moves into the new tab spec.
- FigCraft frames 12099 and 12106 (page 4757): remove or replace only in a design-file edit by a person (owner decision 9). No plan step redraws app frames (DESIGN.md:59).
- Stored 'skydive-session' record (SkyDiveSession.cs:36): left behind as an orphan when the grain goes. A way to remove an old grain record: not found.
- SemanticToolBeltSteps.cs:60-61 is not trash. It is a list of made-up distractor tools for the tool-belt spec. Leave it.

## Done when

1. M1: D2's list test shows no Browser tile; Settings renders no 'Arc Browser & SkyDive' section; git grep -n -i -E 'skydive|tavily' -- software/intochat/browser finds nothing.
2. M2 package spec, stubbed HTTP handler: browser_search with a Brave key returns items with title, address and snippet. With no provider it returns code 'unavailable' and 'Web search isn't set up.'
3. M2 package spec: browser_read on a stub that redirects twice returns the final address, the page's own title and text with no HTML tags. A hop to 169.254.169.254 returns 'not_allowed'.
4. M2 package spec: a 5 MB stub page comes back cut at maxChars with truncated true and a nextCursor. A non-text content type is refused before the body is read.
5. M2 assistant spec in C's integration host (C-A0a): a turn that calls browser_search stops on an approval card that names the search words. After Deny the stub handler has seen zero requests.
6. M2 package spec: the tool's open-tab verb on the screen grain sends one new view, with the new tab row, to a subscribed observer and publishes no WindowOpenRequested.
7. M2 screen test: fresh state renders EmptyState 'No tabs open'. The B1 fixture and B2 goldens at 1240x780 and 860x560 in both default themes show no overflow.
8. M2 by hand on a Mac, screenshots in the pull request: the page fills the pane; a link clicked in the page changes the address field and the tab title; Back returns; close removes the row.

## Depends on

**Steps of the existing plan**

- D1, D1a: the Stage property and the refusal of hidden screens at every opener. M1 uses them to hide Browser.
- D2: applies the stages and edits the app lists once. This brief asks for Hidden where D2 says Preview.
- D4: name and description fixes, and the literal check that keeps 'Arc Browser', 'Arc Spaces' and 'SSRF' out.
- D10, D14: the Browser deletions. Their Settings-row part has to move to M1, because Settings is visible at M1.
- A6: tabs and the Reader choice are saved through grain state (A6). Nothing on this screen promises that tabs are kept before A6 lands.
- C-A1, C-A2: the approval card and the honoured RequiresApproval flag. Without them browser_search, browser_read and browser_tab_create stay off the belt.
- C-A0a: the integration host, for the approval spec and to prove a turn may call the screen grain's verbs.
- C-A3b, C-A3c: screen_read and screen_act, with 'browser' added to the screen tool list once the window is Ready. Close, reload and Reader go through them.
- C-A3d: measure what the extra tool schemas cost plain chat on the default Spark model before the web tools are on by default.
- C-S1, C-S3: the pane structure for the 'Web search' rows, the person-only mark on the search address, and the test of a saved key before it says connected.
- B1, B2: view fixture and goldens for the new screen. B8 pull request 1: a free Dock value (Browser and Notes both use 7 today, B-ui-kit.md fact 21).
- B4: page frame. Browser is exempt by design: its root is a SplitPane, which the host already treats as a full-window root.

**Where the existing plan already covers this app, and where this brief differs**

- D2 sets Browser to Preview at M1. This brief says Hidden at M1: after the deletions the window still has no back, no close and a stale address.
- D10 is an M2 step. This brief moves its Browser deletions to M1: the canned summary, Reader toggle, chips, badges and the Settings rows must not exist in the first honest build.
- D10 deletes the Brave secret slot and egress host. This brief keeps both for the M2 provider. D10 also misses the test that asserts them (Wave1SdkSecretsAndHttpFacts.cs:91-98).
- D10 and D4 do not mention SkyDive's code, the demo tabs, the pinned buttons or Split view. This brief deletes all four at M1.
- D2 hides Spaces, Gallery and Mesh but names no edit to the E2E test that needs them in screen_list (KernelFullSystemDurabilityFacts.cs:10-16, 53). Browser joins that one edit.
- D-honest-apps.md:154 puts a search provider, reader mode and back, forward, close out of scope; DESIGN.md:58 says Browser is not rebuilt. The M2 work here is new scope for the owner to accept.
- D10's ruling stays: the person's typed address is not guarded. Added here: an address supplied by the assistant is guarded and asks first.
- DESIGN.md:221 and :254 give the Assistant three fixed tools plus typed tools for high-value actions. browser_search and browser_read are that; the two tab tools are the optional part.
- B-ui-kit fact 21 and B8 already fix the Dock clash with Notes. B-ui-kit also lists Linux web view support as not in scope; this brief agrees and puts it under later.
- F-spark.md does not mention Browser or SearXNG. Nothing in F is needed by this brief.

**Shared work no step covers yet**

- Web view control (ui-kit; no B step covers it): a fill, header-less mode; reports of the current address and title; back, forward, reload from a C# screen. Additive: DevTools, chat card and ArtCraft share it.
- Open a link in the default browser from a C# screen: a new intent kind. The Dart method and native handlers exist with no Dart caller (desktop_window_service.dart:378; AppDelegate.swift:556).
- A marker for tool results that hold outside text such as web pages, and the chat rule that instructions found in such text are not followed. Not in workstream C.
- Shared tool result and error shapes. Today the descriptor has four fields and the exception two flags (ISoftwareToolContributor.cs:5-9; ToolExecutionException.cs:5-7); tools return hand-written strings.
- Who acted, person or assistant, done one shared way. Only Tasks has a private version (TaskLedger.cs:216). Needed for the later 'Opened by Assistant' mark.
- E2E first-run check: KernelFullSystemDurabilityFacts.cs:63 forbids emptyState on every app but ino. Every app that deletes its demo rows hits it. Change it once.
- macOS plain-http pages: ui/macos/Runner/Info.plist has no App Transport Security entry (not found). A person must check on a Mac whether http addresses load in the page view.
- A design frame for the new layout. No plan step redraws app frames (DESIGN.md:59); owner decision 9 says who may edit the design file.

## Size and risks

M1 slice is S: deletions, renames and one attribute value. M2 slice is L: the tools half is M (two providers, reader with clean text, contributor, Settings rows, specs) and the window half is M (screen rewrite, typed verbs, fixtures). Not counted here: the shared web view item (M; Dart, Swift and Windows), the approval loop (C-A1, C-A2) and the clean-text spike. The checker sized the first brief XL because it needed eight new kit parts, a Follow helper, open-at-item and an MCP bridge; none of those is needed now. If M2 runs short, ship the tools half, keep the tile Hidden and move the window to later.

- Search needs something the person sets up: a Brave key, or a SearXNG service they run. On a bare install job 1 answers 'not set up'. A packaged Mac build cannot start SearXNG by itself.
- Three of the four tools ask first and C-A1 offers only 'Allow once'. A research turn can show four or more cards. Comfortable use needs C-A1a, which is the owner's choice.
- Page text is untrusted. A page can carry text written to steer the assistant, and a crafted address can carry data out. That is why read and open-tab ask first and show the full address.
- Clean text must pass Native AOT with no suppressions. If no safe parser is found, the fallback is a simple tag strip, which reads poorly on many sites.
- browser_read is a plain fetch from the kernel. It does not see what the person sees on signed-in or script-built pages. Chat must say so when the text comes back thin.
- The cluster model takes 12288 tokens (eng/spark/docker-compose.pgx1.yml:91). A long page will not fit; maxChars must default low.
- The window depends on a shared web view change that no workstream owns yet. If it slips, the tile stays Hidden at M2 and only the two web tools ship.
- Changing the shared Viewport and the Mac web view plugin can break DevTools, the chat app card and ArtCraft embeds. Changes must be additive and checked by hand on a Mac.
- Back, Forward, link clicks and the Mac page view cannot be tested in Linux CI; no desktop UI test harness was found. Those checks are by hand with screenshots.
- On Linux the Ready window has no embedded page, only Reader and 'Open in default browser'.
- Whether a tool call made during a turn may call the screen grain's verbs was not traced through the access rules. Prove it in C-A0a's host before the tab tools are built.
- Brave first, SearXNG second is this brief's call. Brave needs an account and sends queries to one company; SearXNG needs a running service. The owner should pick.
- Memory holds a 2026-12-20 decision that apps other than Chat and Settings wait until after GoLive. DESIGN.md:23 says the owner lifted it on 2027-01-02. The M2 scope here still needs his yes.
- Not done in this review: running the app, reading the live screen, reading the live FigCraft document. Behaviour is from source; design facts are from the committed design file.

## What the check changed

- State: the first brief shipped a reduced window straight away. Now Hidden at M1 and Ready at M2, tools first and window second (critic wave 4). What deletion leaves is not good enough to show.
- Removed invented kit parts: Page, Toolbar, Sidebar, VirtualList, Section, ContentState, InlineStatus, Spacer. None is in Node.cs. The layout uses SplitPane, DockPanel, Row, SearchBox, ListItem, EmptyState, Banner.
- Removed Screen.Follow and the new Browser grain. Tabs stay in the screen grain; a tool calls the same verb as the button, and Show already pushes the view to open windows (Screen.cs:355-405).
- Tools cut from six to four and named by the shared rule. Dropped browser_tab_update and browser_tab_delete (close goes through screen_act) and the /mcp/browser claim (SoftwareMcpCatalog.cs:7).
- Approval fixed: search, read and open-tab ask first, because each sends something off the computer. The first brief said 'no approval' for all three and asked only for closing a tab.
- Dropped claims neither the checker nor I could find: a 256 KB view budget (the limit is 2 MiB, ScreenViewCodec.cs:16), a 300 ms re-read default, ReadOnly and Examples on the tool descriptor, ItemId on window open.
- Redirects use the existing Egress.Follow (Egress.cs:102-128), not a second hand-written loop. Search and read stay in their own grains instead of moving into a tab grain.
- Deletions made safe: ContractsAssembly re-point (BrowserSoftware.cs:42); page view header and 460 height kept for DevTools; tool-belt distractor list left alone; Free changed together with the AppHost.
- Storage wording is now 'saved through grain state (A6)'. The new persisted-state name is dropped; old demo tabs are removed by seed id.
- One search provider first (Brave), a second after (SearXNG, which needs its own client that may reach loopback). The first brief listed both with no client or address plan.
- Checker point not accepted as written: 'the only client intent is openWindow'. Four intents exist: Copy, OpenWindow, OpenSettings, CloseWindow (Actions.cs:21-27). An open-link intent is still missing.
- Checker points not confirmed and so dropped, not asserted: 'neurons_call can reach IWebSearch' and 'an agent could approve its own SkyDive proposal'. Access rules were not traced.
- Line fixes: Studio window spec is window_spec.dart:50-57; the Mac plugin also has setBackgroundColor, postWebMessage and setHidden (MacWebViewPlugin.swift:102-139); the package is 925 lines, not 640.
- New findings: D10 deletes a Brave slot that a unit test asserts (Wave1SdkSecretsAndHttpFacts.cs:94, 96); the Settings rows stay visible at M1 unless moved; no plan step owns the web view control.
