# Calculator

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Ready |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | M |

## Verdict

Not ready: read from code, at its own 380 px width the keypad drops to one column of 20 buttons inside a 260 px scrolling box, Enter does not calculate, and the screen calls itself a "Scientific Engine" while it only does + - * / ^ and brackets. A 13-digit answer prints as 1.23E+12 and is then put into a field that cannot read it. The Assistant, the user that most needs sums done right, has no calculator tool and can only open the window. The committed design frame shows a third product (a SUM function, a comma-grouped result, 16 keys, no history) that matches neither the code nor any plan. The parser and the saved history are sound, so this is a medium fix, not a rebuild.

## What it is for

Calculator gives a person and the Assistant the same answer to a sum, worked out by code and not by a model, and keeps one short history of those sums.

**Closest known product:** Closest to the maths line in macOS Spotlight or Numi, plus the history list in Windows Calculator. The AI-native part: the Assistant uses the same calculator and the same history as the person.

**The jobs it must do for real:**

1. Work out a sum. The person types it and presses Enter. The Assistant calls calculator_calculate. Both use the same verb on the same grain (ICalculator.EvaluateAsync, Contracts/ICalculator.cs:37).
2. Find and reuse an earlier result. One history for person and Assistant, newest first. Click a row to reuse its result. Copy the result.

**Why these states:** M1: sums and the saved history are real and the screen already calls its backend, so it is Ready once step D8 makes the keypad fit and the untrue words are gone. The plan puts D8 in M2; it is small and depends on nothing, so this brief asks to move it to M1. If it stays in M2, mark the screen Preview until it lands. M2: Ready with the redesigned one-column screen and two Assistant tools.

## What is real and what is fake today

**Real**

- Paths without a folder are under software/intochat/calculator. All findings are from reading code and the design file. Nothing was run and the live screen was not seen.
- The parser is real: + - * / ^, brackets, unary sign, right-hand power (Internal/ExpressionEvaluator.cs:48-228).
- Divide by zero, a missing bracket, stray text and too-large results return a clear failure (ExpressionEvaluator.cs:16-28,110-115,189-194,212-217).
- One grain owns the history and saves it, capped at MaxTapeEntries, default 50 (Internal/Calculator.cs:17,22,57-61; CalculatorSoftware.cs:20-21).
- Failed sums are not saved (Calculator.cs:42-51).
- The screen's evaluate calls the grain and then re-reads history from it (Internal/CalculatorScreen.cs:128-141). Clear calls the grain's clear (lines 152-158).
- Copy on a history row works in the client (ui/lib/controls/navigation/ic_property_grid.dart:50-58).
- Specs cover operator order, five error cases, the cap and survival of a grain restart (Specs/calculator.feature:9-46).
- Options are validated and bound to the standard config key (CalculatorSoftware.cs:18-28,49-50).
- An outside agent can already drive the screen by control key through the kernel's screen tools (tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:67-68).
- The package has 911 hand-written lines in 11 tracked files.

**Fake or untrue**

- "4x5 keypad": the grid drops to 1 column under 520 px (ui/lib/controls/layout/ic_panel.dart:219) and the window is 380 wide (CalculatorScreen.cs:44). From code.
- Under 560 px the split pane stacks and caps the top pane at 260 px high (ic_panel.dart:143-156), so display, field and 20 buttons scroll inside a small box.
- Enter does not calculate. The field's submit command only stores the text (CalculatorScreen.cs:175-180; sdk/IntoChat.Sdk.UI/Controls/Inputs.cs:70-71).
- "Scientific" in three places, but the parser has no functions, constants or percent (ExpressionEvaluator.cs:200-217).
- Results use 12 significant digits (Calculator.cs:54; CalculatorSoftware.cs:24). By .NET format rules a 13-digit whole number prints as 1.23E+12. Not run.
- That result is put back in the field (CalculatorScreen.cs:138) and the parser cannot read "E" (ExpressionEvaluator.cs:202), so the next key press gives an error.
- After "=", a typed digit is appended to the old result: 42 then 7 gives 427 (CalculatorScreen.cs:116,138). "=" on an empty field saves "0 = 0" (line 111).
- The history on screen is a stored copy (CalculatorScreen.cs:21) that is not reloaded on open (lines 92-93). It is right only while the screen is the sole writer.
- Clear Tape deletes the whole history with no question and no undo (CalculatorScreen.cs:152-158,210).
- Every typed character and every key press is a storage write (CalculatorScreen.cs:96-97,116-117; sdk/IntoChat.Sdk.UI/Screens/Screen.cs:53-57).
- Both manifests list scripts/calculator.cs, which does not exist, and say SandboxScript where the code says HostTrusted (package.manifest.json:9,19-21; CalculatorSoftware.cs:45).
- Icons "equal" and "calculate" are not mapped and draw as a dot (CalculatorScreen.cs:181; CalculatorSettingsContributor.cs:13; ui/lib/theme/ic_icon.dart:244).
- The feature file says the command palette and Assistant tools share this state (Specs/calculator.feature:4). No caller of ICalculator outside the package was found.
- The empty history shows a made-up row, "Ready / Enter an expression or tap the 4x5 keypad" (CalculatorScreen.cs:202).
- The Flutter test named for Calculator renders no calculator (ui/test/productivity_v5_suite_test.dart:116).
- Two settings rows, Max Tape Entries and Significant Digits, that no person needs (Internal/CalculatorSettingsContributor.cs:15-16).

## Design frame against the real screen

- How read. Design: design/IntoChat.figcraft unzipped in memory, document.json node tree. Code: CalculatorScreen.cs. The running screen was not seen; the live tools return 401.
- A frame exists: "Window/Calculator", node 12220, on page 4757 ("18 · App · Calls ... Smart Gallery & Markdraw"). It is 340 by 480. The code window is 380 by 540, minimum 340 by 460 (CalculatorScreen.cs:44).
- Frame: a small grey sum line and a 32 px bold result, then 16 keys (7 8 9 /, 4 5 6 x, 1 2 3 -, 0 . = +), each 64 by 64. Code: 20 keys, adding C ( ) ^ (CalculatorScreen.cs:51-73).
- Frame has no text field, no Evaluate button, no history and no Clear. Code has all four (CalculatorScreen.cs:175-181,200-212).
- Frame text is "SUM(4820 + 38098.50)" and "42,918.50". The parser has no functions (ExpressionEvaluator.cs:200-217) and results have no thousands separator (Calculator.cs:54).
- Code has a split pane, a "Display" panel with a tagline and a "HISTORY TAPE" panel (CalculatorScreen.cs:165-172,204-219). The frame has none of them.
- Frame colours are raw values; no node in the frame has a variable binding. The "=" key is a fixed blue. The code takes colours from tokens through button variants.
- Frame draws a Windows title bar and exists in one light variant only. No dark (WarmInk) frame for Calculator was found.
- Neither the frame nor the code matches the M2 sketch below. The frame has to be redrawn before the sketch can be called designed.

## Target screen at M2

```text
Utility window 380 x 540 (min 340 x 460). Native title bar: Calculator.
+--------------------------------------------------------+
| [ (128 * 4) + 32                     ] [ Calculate ]   |  field, button
| Use + - * / ^ and brackets. Enter calculates.          |  hint
|                                                        |
| 544                                          [ Copy ]  |  result row
| (!) Can't divide by zero. Nothing was saved.           |  errors only
|--------------------------------------------------------|  divider
| History                               [ Clear history ]|  heading row
| (128 * 4) + 32                                    544  |  click = reuse
| 1200 * 0.21                                       252  |
| 19.99 * 3                                       59.97  |
|                                                        |
+--------------------------------------------------------+
No history yet:   "No calculations yet."  (plain muted text)
Clear asks first: "Clear all 12 calculations? This can't be undone."
                  [ Clear history ]  [ Cancel ]
The result row and the error banner never show together.
```

- One column, no sidebar, no panels. Root is a Column (sdk/IntoChat.Sdk.UI/Controls/Layout.cs:62). Padding and maximum width come from B4's page frame. No Panel, SplitPane or PropertyGrid, so no box inside a box.
- No title inside the window. The native title bar already says Calculator.
- Field row: a Row with TextBox key textbox:calc-expression and Button key btn:calc-eval, label Calculate, primary. Step B3 makes the field fill the line. Both keys stay as they are today.
- The field takes focus on open (WithAutoFocus, sdk/IntoChat.Sdk.UI/Controls/ControlBase.cs:132). Enter sends Calculate with the typed value (OnSubmit). Typing updates the draft with no storage write.
- Hint: Text with the muted tone (sdk/IntoChat.Sdk.UI/Controls/Display.cs:9-12).
- Result row: Text with tabular figures and a title type role, plus Button key btn:calc-copy using the Copy intent (sdk/IntoChat.Sdk.UI/Controls/Actions.cs:21-29). Hidden until there is a result.
- Errors: Banner key banner:calc-error, warning tone, as today (CalculatorScreen.cs:186). The typed sum stays in the field. Nothing is saved.
- History heading row: Row with Justify, a Heading "History" and Button key btn:calc-clear. Divider above (Layout.cs:138).
- History rows: ListItem (Display.cs:60-75), key calc-entry:N, sum as title, result as trailing text, newest first, at most 50. Click puts the result in the field. That changes draft text only.
- Empty history is one muted Text line, not the EmptyState node: the E2E test forbids an emptyState node on first read (KernelFullSystemDurabilityFacts.cs:63).
- Clear history opens a ContentDialog (sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30) with Clear history and Cancel. Only Clear history calls the grain.
- All gaps and type sizes come from tokens (sdk/IntoChat.Sdk.UI/Theme/Spacing.cs and type roles). No raw numbers such as today's Gap: 8 (CalculatorScreen.cs:198).
- No model picker and no cluster status. The screen has no AI feature and works the same with the cluster off.
- Every control the Assistant may press has a fixed key: textbox:calc-expression, btn:calc-eval, btn:calc-copy, btn:calc-clear, calc-entry:N.

## Changes a person will notice

- Enter calculates (M1). Today Enter only stores the text (CalculatorScreen.cs:175-180).
- The keypad fits the window without scrolling (M1, step D8). In M2 the keypad goes and the keyboard does the job.
- An empty sum gives "Type a sum first." and saves nothing (M1). Today it saves "0 = 0" (CalculatorScreen.cs:111).
- The field has focus when the window opens (M2). Today no focus is set (CalculatorScreen.cs:175-180).
- The result shows under the field and is not written into the field (M2). That ends "42 then 7 gives 427" (CalculatorScreen.cs:116,138).
- Results are plain digits, never 1.23E+12 (M2).
- Clear history asks once and names the count (M2). Today it deletes at once (CalculatorScreen.cs:152-158).
- Pasted multiply, divide and long-minus signs are accepted (M2). Today "3 × 4" is an error (ExpressionEvaluator.cs:96-97).
- A sum the Assistant did appears in the open window without a click (M2). Today the screen would keep its old copy (CalculatorScreen.cs:21,92-93).
- The window never opens or takes focus because the Assistant did a sum. The tool does not call window_open.
- No nested bordered boxes (M2): today pane frame, panel and property grid each draw a border (ui/lib/controls/layout/ic_panel.dart:44,121,134; ic_property_grid.dart:20-26).
- Long sums in a history row shorten with an ellipsis. Check this in the golden; if the list row does not do it, it is a kit fix for workstream B, not calculator code.

**Wording**

- "Deterministic Scientific Engine" (CalculatorScreen.cs:170) -> removed (M1)
- "Display" panel title (CalculatorScreen.cs:172) -> removed (M1, with D8)
- "HISTORY TAPE" (CalculatorScreen.cs:212) -> "History" (M1)
- "Clear Tape" (CalculatorScreen.cs:210) -> "Clear history" (M1)
- "Evaluate" (CalculatorScreen.cs:181) -> "Calculate" (M1)
- "Type expression, e.g. (128 * 4) + 32" (CalculatorScreen.cs:179) -> "Type a sum, e.g. (128 * 4) + 32" (M1)
- "Ready" / "Enter an expression or tap the 4x5 keypad" (CalculatorScreen.cs:202) -> "No calculations yet." (M1)
- "Deterministic scientific calculator with persistent expression tape." (CalculatorSoftware.cs:42) -> "Quick sums with a saved history." (M1)
- "UI v5 deterministic scientific calculator with 4x5 keypad and persistent tabular-numeral tape." (CalculatorScreen.cs:83) -> "Quick sums with a saved history." (M1)
- "Open Calculator with 4x5 keypad and persistent tape." (CalculatorScreen.cs:86) -> "Open Calculator." (M1)
- "Deterministic scientific calculator and expression history tape for IntoChat OS." (IntoChat.Software.Calculator.csproj:5) -> "Calculator with a saved history." (M1)
- "Feature: Deterministic Scientific Calculator Software" (Specs/calculator.feature:1) -> "Feature: Calculator" (M1)
- "Expression cannot be empty." (Calculator.cs:44) -> "Type a sum first." (M1, with the spec row at calculator.feature:30)
- "Division by zero." (ExpressionEvaluator.cs:113) -> "Can't divide by zero. Nothing was saved." (M2, with calculator.feature:31)
- "Missing closing parenthesis." (ExpressionEvaluator.cs:192) -> "A closing bracket is missing." (M2, with calculator.feature:32)
- "Unexpected token 'x' at position N." / "Expected number at position N." (ExpressionEvaluator.cs:19,215) -> "Can't read 'x'. Use numbers, + - * / ^ and brackets." (M2, with calculator.feature:34)
- "Expected number or expression." (ExpressionEvaluator.cs:176) -> "The sum stops too early. Add a number." (M2)
- "Result is not finite." (ExpressionEvaluator.cs:26) -> "That result is too large to show." or, for a case like (-8)^0.5, "That sum has no real answer." (M2, with calculator.feature:33)
- "Invalid numeric literal." (ExpressionEvaluator.cs:221) -> "Can't read that number." (M2)
- M2 descriptor line, once the tools exist: "Quick sums with a history the Assistant can use too."

## How an agent uses it

**Today**

- No calculator tool exists. The package registers a screen and a settings page only (CalculatorSoftware.cs:52-58).
- The built-in Assistant can only open the window with window_open (software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:387). It cannot read or press app screens yet.
- The one eval case for Calculator expects window_open, not a sum (tests/IntoChat.AI.Eval.Tests.Unit/Fixtures/golden_50_eval_cases.json:5).
- An outside agent on the kernel's MCP endpoint can type into textbox:calc-expression and press btn:calc-eval with screen_act (KernelFullSystemDurabilityFacts.cs:67-68).
- A tool added today would reach the Assistant with no extra wiring: contributed tools are already put on the belt (CapabilityRoutingContextProvider.cs:249-255).
- If anything called the grain directly, the open window would not change: the screen keeps its own copy of the history (CalculatorScreen.cs:21).
- The fallback tool matcher files the word "calculator" with open-a-window words (sdk/IntoChat.Sdk.AI/Embeddings/MatryoshkaSemanticProjection.cs:16).
- A test lists a made-up tool, calculator_convert_units, as a decoy (software/intochat/assistant/Specs/Steps/SemanticToolBeltSteps.cs:71). Step D3 removes it.

**Target tools**

- calculator_calculate(expression) -> text such as "(128 * 4) + 32 = 544"; the sum is saved to the shared history. A bad sum returns the plain error and saves nothing. No approval. Calls ICalculator.EvaluateAsync.
- calculator_list(limit?) -> the newest sums, one "sum = result" per line, 10 by default, 50 at most; "No calculations yet." when empty. Read only. No approval. Calls ICalculator.GetHistoryAsync.
- screen_read(app: calculator) -> title, view generation and the named controls, only while the window is open. Generic tool from step C-A3b; Calculator is on its default list. No approval.
- screen_act(app: calculator, key, value?) -> presses a named control, for example btn:calc-clear. Generic tool from step C-A3c. Asks first on every call. Clear then also shows its own dialog.
- No calculator_clear tool. Clearing is not a core job, and nothing reads the approval flag today (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:8). A person clears from the screen.
- Nothing in this app is person-only: it has no secrets, pairing or imports. It uses no microphone, sends nothing off the computer and spends nothing.

**Example**

Person: "We sold 128 seats at 4 each plus a 32 setup fee. What is the total?"
Assistant calls calculator_calculate({"expression":"(128 * 4) + 32"}).
Result text: "(128 * 4) + 32 = 544". No approval card, because nothing is deleted, overwritten, spent or sent.
Assistant answers: "The total is 544."
If the Calculator window is open, the row "(128 * 4) + 32   544" appears at the top of History. The window is not opened or focused.
Later: "What was that total again?" The Assistant calls calculator_list({"limit":5}) and reads the same row.

## Speed and load

- Every typed character is a storage write (CalculatorScreen.cs:96-97,180; Screen.cs:53-57). Once A6 lands that is a disk write per key. Use ShowEphemeral for the draft (M1).
- Every keypad press is a round trip plus a storage write (CalculatorScreen.cs:116-117). ShowEphemeral in M1; gone with the keypad in M2.
- The screen saves a second copy of the whole history in its own state (CalculatorScreen.cs:21). Remove it in M2; the grain is the only store.
- The parser has no length or depth limit and calls itself for every bracket and sign (ExpressionEvaluator.cs:135,159,183). Cap both before a tool can feed it (M2).
- The grain rewrites the whole history array on each sum (Calculator.cs:57-61). Fine at the default cap of 50. Leave it.
- The screen sends at most 50 history rows. That is far below the 2 MiB view limit (sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:16).
- The tool returns one short line of text, so it adds almost nothing to a small local model's context.

## Work

**For M1**

1. D3: delete software.json (same bytes as package.manifest.json) and regenerate package.manifest.json from the descriptor. That removes the missing scripts/calculator.cs entry and the wrong isolation value.
2. D8, moved here from M2: one column root in place of the split pane (Internal/CalculatorScreen.cs:214-219), so all 20 keys fit 380 by 540. With B4's grid rule the keypad stays 4 columns.
3. Remove untrue words: "Deterministic Scientific Engine" (CalculatorScreen.cs:170), "scientific" (CalculatorSoftware.cs:42, csproj:5), "UI v5 ... 4x5 keypad" (CalculatorScreen.cs:83,86). D4 does not list these.
4. Rename labels in the same change as the spec that asserts them (Specs/CalculatorSteps.cs:123): HISTORY TAPE to History, Clear Tape to Clear history, Evaluate to Calculate.
5. Enter calculates. The text box's submit must carry the typed value, because screen_act sends a text box value through OnSubmit (sdk/IntoChat.Sdk.UI/Runtime/ViewNodes.cs:102) and the E2E test relies on it.
6. Empty field plus = no longer saves "0 = 0" (CalculatorScreen.cs:111). Replace the made-up "Ready / tap the 4x5 keypad" row (line 202) with a plain "No calculations yet." row.
7. Typing and key presses stop writing to storage: use ShowEphemeral (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59) in the two handlers at CalculatorScreen.cs:96-97 and 116-117.
8. Delete CalculatorSettingsContributor and its registration (CalculatorSoftware.cs:57). Keep CalculatorOptions as config only; the spec sets MaxTapeEntries through it.
9. Fix the two icon names that are not mapped and draw as a dot: "equal" (CalculatorScreen.cs:181) and "calculate" (goes with the settings contributor). Make the two version numbers agree (1.6.0 and 1.0.0).
10. Rewrite the feature file header (Specs/calculator.feature:1-4): drop "Scientific" and the claim that the command palette and Assistant tools share this state. Nothing calls ICalculator outside the package.
11. B1 and B2: add the calculator fixture and goldens at 380 by 540 in both themes. D's rule applies: a change to this screen updates its fixture and golden in the same pull request.
12. History is saved through grain state (A6). No calculator work; the restart spec (calculator.feature:36-46) already covers the grain.

**For M2**

1. Number handling (Internal/ExpressionEvaluator.cs, Internal/Calculator.cs:54): decimal arithmetic for + - * /, results as plain digits with no E, and a clear refusal where digits would be lost.
2. Parser guards (ExpressionEvaluator.cs:135,159,183): cap input at 1,000 characters and nesting at 64, so a long run of brackets cannot crash the kernel. Accept pasted multiply, divide and long-minus signs.
3. Error wording (see copy_fixes) in the same change as the spec rows that check it (Specs/calculator.feature:30-34). Split "not finite" into too large and no real answer.
4. Contract (Contracts/ICalculator.cs): keep the three verbs and both signals. Add an observer interface with Subscribe and Unsubscribe, copied from Chat (software/intochat/chat/Contracts/IConversation.cs:15-21,59-62).
5. Grain (Internal/Calculator.cs): notify observers after each saved sum and after clear. Do not save an unchanged repeat of the last sum.
6. Screen rewrite (Internal/CalculatorScreen.cs) to the sketch: field, Calculate, result with Copy, history rows, Clear history. Delete the keypad, the Display panel, the property grid and the press-key signal.
7. Screen state keeps only draft text, last result or error, and the clear-pending flag. History is read from the grain on start, on window attach (Screen.cs:211), after own actions and on the observer call.
8. Clear history asks first with ContentDialog (sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30), the same pattern as step C-C5.
9. New Internal/CalculatorToolContributor.cs with calculator_calculate and calculator_list, registered in CalculatorSoftware.ConfigureServices the way Tasks does (software/intochat/tasks/TasksSoftware.cs:56).
10. Tool routing, agreed with workstream C: add arithmetic words to the fallback matcher (sdk/IntoChat.Sdk.AI/Embeddings/MatryoshkaSemanticProjection.cs:16) and one arithmetic eval case beside tc_04.
11. Specs (Specs/calculator.feature, CalculatorSteps.cs): replace the keypad scenario (feature:48-50, steps 86-128, fields 18-20) with: Enter reaches the grain; tool sum shows on the open screen; limits; clear asks.
12. Re-capture the B1 fixture and B2 goldens at 380 by 540 and 340 by 460 in both themes. Replace D8's "20 keys" test and the Flutter hand copy (ui/test/productivity_v5_suite_test.dart:116) with the fixture.
13. Keep control keys textbox:calc-expression and btn:calc-eval, so the E2E test (tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:67-68,100-103) and steps C-A3b and C-A3c need no change.

**Later**

- "Added by Assistant" on history rows. Needs shared who-acted work that no step covers today.
- Open Calculator at one history entry from a chat reply. Needs an item id on window open; no step covers it.
- Structured tool results and error codes, once one shared shape exists. Until then the tools return plain text, as Tasks does.
- Percent, square root, constants and unit conversion. Build only if the owner wants the word "scientific" back.
- Maths from the command palette with "=" on the same grain. The old feature file promised it; nothing builds it.
- Esc clears the field and a send-after-pause for typing. Both need a generic text box property in the kit; none exists.
- Thousands separators and local number formats (the design frame shows 42,918.50).
- Delete one history entry.
- An on-screen keypad again, only if a touch client ships. A phone client is a non-goal of this iteration.
- Lift the copied observer code into a shared screen helper if three or more apps end up carrying it.

## What gets deleted

**Safe to delete in M1**

- software.json: same bytes as package.manifest.json (diff is empty). Searched os, sdk, software, tests, tools, ui, eng and workflows for "software.json": no reader. Step D3 deletes all 16.
- The scripts entry in package.manifest.json:19-21. scripts/calculator.cs is not on disk. Searched software, sdk, os, tests, ui for the path: only the two manifests name it. D3 regenerates the file.
- Internal/CalculatorSettingsContributor.cs and its registration (CalculatorSoftware.cs:57). Searched software, sdk, os, tests, ui: no other user. No test names its two rows.
- Tagline "Deterministic Scientific Engine" (CalculatorScreen.cs:170). No test or other file contains the string.
- Bundle description and operation text with "UI v5" and "4x5 keypad", and the stray version 1.6.0 (CalculatorScreen.cs:82-86). No test reads them; replace with the plain line and 1.0.0.
- Made-up row "Ready / Enter an expression or tap the 4x5 keypad" (CalculatorScreen.cs:202). No test reads it. Replace with a plain row; do not use EmptyState.
- Feature header claim about the command palette and Assistant tools (Specs/calculator.feature:2-4). It is prose; no step binds to it.

**Delete only together with its replacement**

- Split pane root and "Display" panel (CalculatorScreen.cs:165-172,214-219): with step D8's one-column layout.
- Label "HISTORY TAPE" (CalculatorScreen.cs:212): with the spec line that asserts it (Specs/CalculatorSteps.cs:123).
- Keypad, its grid and the press-key signal (CalculatorScreen.cs:31-32,51-73,99-118,189-198): with the M2 screen, the "btn:key:=" assertion (CalculatorSteps.cs:124), D8's 20-key test and new goldens.
- Keypad scenario and its steps (Specs/calculator.feature:48-50; CalculatorSteps.cs:86-128 and fields 18-20): delete together, with the new screen scenarios. A field left written but unread can fail the build.
- View-state fields Display and Tape (CalculatorScreen.cs:19,21): only with the M2 screen that reloads history from the grain on start. The E2E test reads "523" after a kill (lines 100-103). Keep ids 0 and 2 reserved.
- Flutter test title that names Calculator (ui/test/productivity_v5_suite_test.dart:116): with D8's new test, then with the B1 fixture.
- Icon name "equal" (CalculatorScreen.cs:181): with the button relabel, replaced by a mapped icon or none.
- Docs that list intochat/calculator under SandboxScript (docs/specs/isolation-and-custody.md:25; README.md:131): with D3's manifest change; hand the two lines to step A15.
- Do not delete: signals calculator.evaluated and calculator.history.cleared, and the verbs GetHistoryAsync and ClearHistoryAsync. Specs assert them (CalculatorSteps.cs:50-52,65,77).
- Do not delete: EvaluateExpressionCommand (Contracts/ICalculator.cs:25-26) unless the spec step that sends "calculator.ui.evaluate" by name (CalculatorSteps.cs:112) changes with it.
- Do not rebind or rename btn:calc-eval or textbox:calc-expression. The E2E test presses them (KernelFullSystemDurabilityFacts.cs:67-68).

## Done when

1. M1: the D2 list test shows Calculator with no Preview mark; git ls-files finds no software/intochat/calculator/software.json; D3's manifest test passes for calculator.
2. M1: a calculator test finds a column root and no split pane, and the golden at 380 by 540 in both themes shows every key with no overflow error.
3. M1: a case-sensitive search of software/intochat/calculator (generated files left out) finds none of: Scientific, scientific, 4x5, UI v5, HISTORY TAPE, scripts/calculator.cs.
4. M1: a spec sends the text box's submit with value "(128 * 4) + 32" and the grain history then holds "(128 * 4) + 32 = 544". Twenty typing requests emit no StateChanged signal.
5. M2: a spec calls calculator_calculate with "(128 * 4) + 32"; the text contains 544 and GetHistoryAsync returns the entry. With "10 / (5 - 5)" it returns the error text and the history length is unchanged.
6. M2: with the screen open and subscribed, a calculator_calculate call raises the screen's view generation and the view contains the new result, with no request sent to the screen.
7. M2: "1234567 * 1234567" gives 1524155677489; "1 / 100000" gives 0.00001; a 5,000-character sum and 500 nested brackets each return an error and the test host keeps running.
8. M2: the clear signal alone leaves the history and shows the dialog; Clear history empties it; Cancel keeps it. The E2E test passes with its calculator lines (63, 67-68, 100-103) unchanged.

## Depends on

**Steps of the existing plan**

- A6: history and screen draft are saved through grain state (A6). Without it nothing survives a restart on a default install.
- D1 and D2: the readiness property and the list test that shows Calculator as Ready.
- D3: deletes software.json, regenerates the manifest with a test, and removes the decoy tool name calculator_convert_units.
- D8: one-column layout so the keypad fits. The plan has it in M2; this brief asks for it in M1.
- B1 and B2: calculator fixture and goldens. They are the proof for both layouts and replace the hand-copied Flutter view.
- B3: the text field fills the line beside Calculate. B's own list of rows that change names this one (CalculatorScreen.cs:173).
- B4: page padding and maximum width for the column root, and the grid rule that keeps the M1 keypad at 4 columns.
- B5: one border per level, so a panel inside a panel stops drawing a second box in the M1 layout.
- B11 and D4a: the copy check that keeps "UI v5" and the removed claims out of screen text. Both are M2.
- C-A3a, C-A3b, C-A3c: the tool belt rules and the generic screen read and act tools. Calculator is on their default list, so its control keys must stay stable.
- C-A1: the approval card that every screen_act call shows. The two typed tools do not need it.
- C-A3d: measures what the fixed tool belt costs on the default cluster model. Calculator's two tools compete for the same limit of twelve tools per turn.
- C-C5: the ask-first dialog pattern that Clear history copies. A15 (M4): the two doc lines that name Calculator under the wrong isolation.

**Where the existing plan already covers this app, and where this brief differs**

- D's decision table: Calculator is Ready and only D8 is planned, in M2. Agreed on Ready; this brief moves D8 to M1. This brief adds truth wording, Enter, number fixes, two tools and a redesign.
- D8 and B4's done-when keep a 20-key, 4-column keypad. This brief keeps it for M1 and removes it in M2. That is a disagreement; the owner decides. D8's key test and the golden are then replaced in M2.
- If the owner accepts the M2 sketch before D8 starts, D8 can go straight to the no-keypad column and skip a test that M2 deletes. B4 then needs another grid picture for its 4-column proof.
- D lists "new Assistant tools for calculator" and "live update of an open screen" as not in scope. This brief adds both in M2, inside the package, with code patterns that exist today.
- D4's truth sweep does not list calculator files or the word "scientific". This brief adds them to M1.
- D14 deletes settings rows nothing reads. Calculator's two keys are read (Calculator.cs:53-58), so D14 keeps them. This brief removes the rows anyway and keeps the keys as config.
- D3 already covers software.json, the manifest and the decoy tool name. Nothing to add.
- C-A3b and C-A3c already put Calculator on the Assistant's screen tool list. Agreed. DESIGN.md section 14 keeps typed tools for high-value actions; calculator_calculate is one.
- B1 already lists a calculator fixture. Agreed. This brief adds a golden at the 340 by 460 minimum size, which B2 does not ask for.
- DESIGN.md section 3 makes redrawing FigCraft pages a non-goal. The M2 layout therefore has no frame; see needs_new_shared_work.

**Shared work no step covers yet**

- A FigCraft frame for the M2 Calculator layout, light and dark. Frame 12220 shows a different app. No step draws it; B9a and B10 only update values and export pictures. It needs a person to edit the file.
- Who acted, person or Assistant, on a saved item. A tool call carries only the brain id (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19). No step covers it. Only the Later label needs it.
- One shared shape for tool results and errors. No step covers it. Calculator returns plain text until one exists.
- A named owner for the fallback tool-matching word table (sdk/IntoChat.Sdk.AI/Embeddings/MatryoshkaSemanticProjection.cs:16). Every app that adds a tool must edit it; no step names it.
- Not needed for Calculator, but worth one step if other apps copy it: a shared screen helper for "follow my backend", in place of each app copying Chat's observer and its renew timer.

## Size and risks

M1 is small: a one-column layout, wording, one submit fix, two deletions and a manifest that D3 regenerates. M2 is medium: almost every one of the 11 files changes (number handling and parser guards, an observer on the contract and grain, a screen rewrite, a new tool contributor, most spec steps), plus three files outside the package (the matcher table, one eval fixture, one Flutter test). It assumes A6, D1 to D3, D8, B1 to B5 and C-A3a to C-A3c have landed. It does not need any shared work that is not in the plan, because the label, the open-at-item link and the structured results were moved to Later.

- Removing the keypad in M2 goes against D8, B4's done-when and the committed design frame. If the owner wants it kept, keep D8's layout and skip the keypad deletion in m2_work item 6. The rest stands.
- Ready at M1 depends on D8 moving from M2 to M1. If the owner keeps the plan's order, the M1 state is Preview.
- No design frame exists for the M2 layout. Building from the sketch breaks the design-authority rule until a frame is drawn or the owner signs off on the goldens.
- A local model may do the sum in its head and skip the tool. The eval case and step C-A3d are the only guards. No promise can be made before that measurement.
- Moving + - * / to decimal changes how results print. The five expected results in Specs/calculator.feature:15-20 should hold, but this was not run. Powers with fractions stay rounded; say so in the tool text.
- The observer copied from Chat expires after 10 minutes unless renewed (software/intochat/chat/Internal/Conversation.cs:123; ChatScreen.cs:765-772). Miss the renew timer and live update stops silently.
- The E2E test drives this screen by control key and reads "523" after a kill. It needs a Postgres server, so a normal CI run may not catch a break. Run it by hand for the M2 change.
- Assistant sums share the 50-entry history and can push out the person's own. The who-added label is Later. Watch it in use.
- At the 340 px minimum width, four keys may not meet B4's 72 px floor once padding is taken off, and the M1 keypad would drop to 3 columns. Test D8 at the minimum size, not only at 380.
- D8's keypad test and golden are built in M1 and replaced in M2. That is a few hours of throwaway work, accepted so M1 does not wait for the design decision.
- framework/examples/Calculator is a different, frozen example (IntoChat.slnx:4-5). Do not touch it or confuse the two.
- DESIGN.md and D-honest-apps.md were edited by another session while this was written. Plan items are cited by step id, not line. Re-check step ids before work starts.
- Nothing here was seen running. The keypad collapse and the E-notation result are read from code and .NET format rules. Confirm both on a real window before M1 sign-off.

## What the check changed

- A design frame does exist (Window/Calculator, node 12220, 340 by 480). The first brief said none was known. It shows a result line and 16 keys with no history, so it supports neither the code nor the sketch.
- Removed kit parts that are not in code: Page, Toolbar, Section, VirtualList, InlineStatus, ContentState, Follow. The sketch now uses Column, Row, TextBox, Button, Text, Banner, ListItem, Divider, ContentDialog.
- Live update is now named: the grain observer pattern Chat already uses (IConversation.cs:15-21; ChatScreen.cs:195-200,283-288). No new shared helper is assumed.
- Tools cut from three to two. calculator_clear is gone: nothing reads the approval flag today and clearing is not a core job. calculator_evaluate became calculator_calculate, the word on the button.
- Moved to Later, each for lack of a plan step: the "added by Assistant" label, entry ids, open-at-item, the "Open in Calculator" card, /mcp/calculator and JSON result envelopes.
- Kept the three contract verbs and both signals. The first brief renamed and merged them, which broke spec steps it did not list (CalculatorSteps.cs:50-52,65,77,112).
- Split into milestones on the plan's own steps: M1 is D3, D8 moved up from M2, wording and Enter; M2 is numbers, tools and the redesign. State is Ready at both. "Take it out of the dock" was dropped.
- "Exact answers" removed. Results are double values printed to 12 digits, and a 13-digit whole number prints in E notation. M2 now carries a decimal and plain-digit fix before any tool ships.
- The Enter fix must carry the typed value. screen_act sends a text box value through OnSubmit (ViewNodes.cs:102), so a value-less submit would break the E2E test at lines 67-68.
- Empty history is a plain text line, not EmptyState, because the E2E test forbids an emptyState node on first read (line 63). Control keys are kept so that test needs no edit.
- Size raised from S to M. The first figure hid the shared work in its last clause and counted 354 generated lines; hand-written source is 911 lines.
- Fixed wrong facts: the view limit is 2 MiB, not 256 KB; Space.Xs and Space.Sm are tokens, not trash; reading the caller is already shared; "not finite" also covers not-a-number results.
- Storage wording is now "saved through grain state (A6)". No engine is assumed.
- Settings rows are still removed, but for the right reason: the keys are read by code, so D14 would keep them; they are removed because no person needs them, and kept as config.
