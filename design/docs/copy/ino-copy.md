# Ino copy deck

Generated from `packages/ui/lib/src/copy/ino_copy.dart` by `scripts/copy_deck.py`. Change the strings there, then run the script. Voice: `Cowork/30 Projects/IntoChat/voice-profile.md`; a banned-word pass ran on every string.

## First run and empty states

| Key | Text |
|---|---|
| `firstRunGreeting` | Hi, I’m Ino. Before I can help, I need a model to think with. You can change this later. |
| `firstRunQuestion` | How should Ino run? |
| `firstRunCloud` | IntoChat Cloud |
| `firstRunCloudDetail` | Pay as you go from prepaid credits. You top up in Billing. |
| `firstRunKey` | My own API key |
| `firstRunKeyDetail` | Anthropic, OpenAI, xAI or DeepSeek. You pay them directly. |
| `firstRunLocal` | On this computer |
| `firstRunLocalDetail` | Ollama found with 2 models. Free and private, but slower. |
| `firstRunCloudDone` | Done. I run on IntoChat Cloud and use your credits in Billing. Ask me anything, or try “push all Acme deals that slipped to next month”. |
| `firstRunLocalDone` | Ready. Your answers stay on this computer. Local models are slower and some apps need a cloud model; you can switch in Settings › AI models. |
| `firstRunKeySkipped` | OK, no key for now. Pick another way: |
| `firstRunHeld` | Got it. I’ll answer that as soon as you pick how I run. |
| `emptySessionTitle` | What do you need? |
| `composerPlaceholder` | Ask anything. |
| `todayEmpty` | Nothing open. New sessions land here. |
| `favouritesEmpty` | Drag a session here to keep it on top |
| `historyEmpty` | Nothing in History yet. Sessions you close land here. |
| `historyNoMatch` | No session called “<what you typed>”. |

## Sample prompts (empty session)

1. Pull last week’s deals as a spreadsheet
2. Which accounts had no activity in 60 days?
3. Draft a follow-up to my last meeting
4. Push all Acme deals that slipped to next month

## Errors

Each error says what happened, what didn't, and the one thing to do next.

| Key | Text | Action | When |
|---|---|---|---|
| `model-timeout` | Claude Sonnet 5.5 didn’t answer in 60 seconds. Nothing changed. | Try again | The model took too long. |
| `model-busy` | Anthropic is busy. I’ll try again in 20 seconds. | Try now | The provider is rate limiting. Ino keeps trying (spinner). |
| `key-rejected` | Anthropic rejected your API key. Replace it in Settings › API keys and I’ll carry on. | Replace key | Your own provider key is wrong or revoked. |
| `local-down` | Ollama isn’t running on this computer. Start it, or switch to a cloud model. | Switch model | The local model server is off. |
| `out-of-credits` | You’re out of credits, so I stopped halfway. Add credits and I’ll finish this. | Add credits | Credit balance hit zero. |
| `spend-limit` | You hit your €100 monthly limit. Raise it in Billing, or wait until 1 November. | Open Billing | The monthly spend limit is reached. |
| `offline` | You’re offline. I’ll send this when you’re back. | — | No network. Ino keeps trying (spinner). |
| `signed-out` | Slack signed you out. Sign in again and I’ll pick up where I stopped. | Sign in again | A connection needs a new sign-in. |
| `not-allowed` | Your Salesforce connection doesn’t allow Delete, so I didn’t remove the 3 duplicates. | Open connection | The connection’s rights don’t cover the change. |
| `app-off` | Morning Brief is off. Turn it on and ask again. | Turn on | The app that does this is switched off. |
| `no-app` | None of your apps can read Tripletex yet. Paste a link to one and I’ll install it. | Install app | No installed app covers the request. |
| `app-failed` | Salesforce stopped answering after 12 of 14 changes. The other 2 didn’t go through. | Retry the 2 | An app failed partway through a job. |
| `file-too-big` | That file is 48 MB. I read files up to 25 MB. | — | An attachment is over the limit. |
| `file-type` | I can’t read .pages files. Export it as PDF or Word and send it again. | — | An attachment type isn’t supported. |
| `too-long` | This session is too long for Claude Sonnet 5.5. I can start a new one with a summary of this. | New session with summary | The session no longer fits the model. |
| `unknown` | Something broke on our side. Nothing changed. Try again in a minute. | Try again | Anything else. |
