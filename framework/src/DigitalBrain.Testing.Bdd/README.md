# DigitalBrain.Testing.Bdd

Reqnroll BDD bindings, per-scenario `TestOS` context, and an in-memory Gherkin runner for DigitalBrain neurons, screens, and reactive behaviors. No Orleans or external test framework is referenced.

## Contents

- `TestOsBddContext`: per-scenario container holding `TestOS Os`, `IBrain Brain`, `TestClock Clock`, journaled signals, active `IScreen` sessions, and async cleanup.
- `CoreBrainSteps` (`[Binding]`): shared steps for resetting `TestOS`, advancing `TestClock`, and asserting journaled signals.
- `InMemoryFeatureRunner`: lightweight Gherkin parser and step runner for executing `.feature` text in memory without MSBuild.

## Consumer Setup (`reqnroll.json`)

Add `reqnroll.json` with `CopyToOutputDirectory="PreserveNewest"` so Reqnroll discovers shared bindings from `DigitalBrain.Testing.Bdd`:

```json
{
  "$schema": "https://schemas.reqnroll.net/reqnroll-config-latest.json",
  "bindingAssemblies": [
    {
      "assembly": "DigitalBrain.Testing.Bdd"
    }
  ]
}
```
