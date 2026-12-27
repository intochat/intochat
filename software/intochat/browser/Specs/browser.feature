Feature: Browser, Private Search, SSRF-Safe Reader & Durable SkyDive Co-Browsing (intochat/browser)

  Scenario: WebSearch never returns fake intochat.local URLs and WebReader blocks private/IMDS SSRF targets
    Given "alice" boots BrowserSoftware with all external search providers failing
    When "alice" searches "orleans grains"
    Then WebSearch throws WebSearchUnavailableException and never returns an "intochat.local" URL
    When "alice" calls WebReader.Read on "http://169.254.169.254/latest/meta-data/"
    Then EgressPolicy blocks the request as a forbidden SSRF target

  Scenario: SkyDiveSession persists state, halts on BargeIn, and gates mutating actions fail-closed
    Given "alice" boots BrowserSoftware with all external search providers failing
    When "alice" navigates SkyDiveSession to "https://example.com" and proposes "click" on "#checkout"
    And SkyDiveSession deactivates and reactivates
    Then the pending proposal remains paused until owner calls ApproveProposalAsync
    When owner triggers BargeInAsync
    Then BargeInActive becomes true and MoveCursor is ignored

  Scenario: Arc BrowserScreen opens tabs, toggles Split View, and summarizes with Page Companion
    Given "alice" boots BrowserSoftware with all external search providers failing
    When "alice" opens "app.browser", adds a tab, and enables Split View
    Then BrowserScreen renders both primary and split viewports and records browser tabs telemetry
