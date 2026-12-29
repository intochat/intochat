# Ino scenarios

25 scripted scenarios in the OS prototype. Each one is built from cards in the inventory (`/cards/`) and stands for a way people use AI assistants at work. Fake data, Nordlys AS, as everywhere else in the prototype.

**Run one:** in Ino, type `/scenario` in the composer (or `/sc` and Return). A picker lists all 25; type after `/scenario ` to filter by title, prompt or kind of work, then pick one with the arrows and Return, or click it. It plays in the current session when that session is empty, otherwise in a new session in the same window. This is the only way in: scenarios are not in the OS palette, and typing a prompt by hand gets the normal reply. The code is in `apps/os/lib/apps/chat/scenarios.dart`.

## What the research says

Outside coding, people use AI assistants for information work: finding things out, getting advice for a decision, and writing, most of it editing text they already have. Handing over a whole task is growing fastest.

| Finding | Source |
|---|---|
| Practical guidance, seeking information and writing make up nearly 80% of ChatGPT conversations. Writing is the most common work task, and most of it is editing, critiquing or translating the user's own text. The paper says the value comes mainly from decision support. | OpenAI and NBER, [How People Use ChatGPT](https://www.nber.org/papers/w34255), Sept 2025 |
| Directive conversations, where the user hands Claude the whole task, rose from 27% to 39% in eight months. 77% of business API use is automation. Office and admin tasks are about 10% of API traffic. | Anthropic, [Economic Index, September 2025](https://www.anthropic.com/research/anthropic-economic-index-september-2025-report) |
| The most common and most successful work activities with Copilot are gathering, writing, processing and communicating information. | Microsoft Research, [Working with AI](https://arxiv.org/abs/2507.07935), 2025 |
| 86% of horizontal enterprise AI spend goes to copilots. Customer success and sales are among the largest departmental uses after coding. | Menlo Ventures, [State of Generative AI in the Enterprise 2025](https://menlovc.com/perspective/2025-the-state-of-generative-ai-in-the-enterprise/) |

So the set leads with looking up, summarising and writing, gives decision help its own scenarios, and shows delegation (bulk changes, scheduled jobs, watches) always behind a card you approve.

## The 25

| # | Title | Prompt | Category | Cards |
|---|---|---|---|---|
| 1 | Who signs the Fjordline renewal | Who signs the Fjordline renewal, and where does it stand? | Look up | Record ×2 |
| 2 | Polar Frakt open cases | Does Polar Frakt have open cases older than 7 days? | Look up | Table, Choice, Draft |
| 3 | Invoices over 30 days overdue | Which invoices are more than 30 days overdue? | Look up | Table, Choice, Draft ×2 or ×4 |
| 4 | Brief: call with Ingrid, Havbris | Brief me for my 14:00 call with Ingrid at Havbris | Summarise | Job, Record |
| 5 | Follow-up to Ingrid | Draft a follow-up to Ingrid after today's call, mention the Bergen depot | Write | Draft |
| 6 | Wrong VAT number on INV-2291 | Polar Frakt says INV-2291 has the wrong VAT number. Fix it and tell them. | Clean up data | Change preview, Draft |
| 7 | Reply to Lars, rewritten | Make my reply to Lars shorter and friendlier: "…" | Edit | Choice, Draft (Slack) |
| 8 | Spedition Krause, in German | Translate the email from Spedition Krause and draft an answer in German | Translate | Draft (German) |
| 9 | Merge duplicate contacts | Find duplicate contacts and propose merges | Clean up data | Job, Approval |
| 10 | Fill in missing industries | Fill in Industry on accounts where it's blank | Clean up data | Job, Approval |
| 11 | Quiet leads to Nurture | Move leads untouched for 90 days to Nurture | Clean up data | Choice, Approval |
| 12 | Erik's accounts during his leave | Erik is on leave from Monday. Reassign his accounts. | Clean up data | Choice, Approval |
| 13 | Forecast since Friday | What changed in commit and best case since last Friday? | Analyse | Table |
| 14 | Big deals gone quiet | Which deals over €50,000 have had no activity in 3 weeks? | Analyse | Table, Approval |
| 15 | Pipeline against target | Show weighted pipeline against target by region | Chart | Chart, two series |
| 16 | Lead sources that convert | Compare how webinar, paid and referral leads turn into opportunities | Chart | Chart |
| 17 | Weekly: deals that slipped | Every Monday at 08:00, send me the deals that slipped | Schedule | Choice, Change preview |
| 18 | Watch: invoices over €5,000 | Tell me when an invoice over €5,000 passes 30 days overdue | Monitor | Change preview, Job, Choice, Draft |
| 19 | Import Nor-Shipping leads | Import the Nor-Shipping leads spreadsheet and skip duplicates | Import | Job, Table, Choice, Job |
| 20 | New Datalogic prices | Update unit prices from the Datalogic price list and show the % change | Import | Table, Approval |
| 21 | Research: Vestland Kjøling | Research Vestland Kjøling before my call: size, news, who we know there | Research | Job, Record |
| 22 | Who gets the Kystlink lead | Maja and Sara both want the Kystlink inbound lead. Who should get it? | Decide | Choice, Change preview |
| 23 | The missing Forecast tab | Why can't I see the Forecast tab in Salesforce? | How to | Choice, Draft (Slack) |
| 24 | Discount requests under 5% | Approve the pending discount requests under 5% | Approve | Approval |
| 25 | Chase Bergen Bryggeri | Remind me Thursday to chase Bergen Bryggeri, and log it on the account | Remind | Change preview |

Tested end to end in headless Chrome: all 25 run from the `/scenario` picker, every card answered, no console errors. All 25 also play with the keyboard only (2026-10-27): every waiting card docks in place of the composer and is answered by its number (SPEC §7 Keyboard). Every branch is scripted: rejecting, cancelling, discarding, stopping a job and each Choice option all get their own answer.

## New card: Draft

Writing is the largest work use in every study above, and the inventory had no card for it. **Draft** is an email, Slack message or SMS that Ino wrote. Everything is pre-filled; click the recipient, subject or text to correct it in place, then Send, Send later (when Ino offers a time) or Discard. Ino never sends without that click. States: pending, sending, sent, scheduled, discarded, error, light and dark, in `/cards/` under Cards › Draft. The source line names the app that sends it: Gmail, Slack or the SMS gateway.

## Small changes to existing cards

- Approval takes `systemName`, so "Saving to …" names the right system (it said Salesforce for every approval).
- Change preview creates as well as changes: when every field is empty today (a new task, scheduled job or watch), the button says Create and the answered line says "Created …". New state in `/cards/` under Change preview › Creates a record.
- Record, Choice and Approval take the card source from the scenario, so a job that reads the web says Web, and a scheduled job says Jobs.
