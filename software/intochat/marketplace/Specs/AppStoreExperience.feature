Feature: Clean 4-Tab IntoChat Marketplace App Store

  Scenario: Marketplace renders 4 clean tabs with official icons and zero raw Gherkin blocks
    Given the owner opens "app.marketplace"
    Then the rendered view contains tabs "discover, apps, connectors, installed"
    And the rendered view contains 0 CodeBlock nodes and 0 MasterDetail nodes

  Scenario: Installing a connector requires explicit Permission Consent modal approval
    Given the owner opens "app.marketplace"
    When the owner switches to tab "connectors" and clicks Install on "github"
    Then "modal:install-consent" opens listing plain-English permissions
    When the owner clicks "btn:confirm-install"
    Then "github" appears in the "installed" tab with status "Installed"

  Scenario: Install by Link scans URL safety and routes through Permission Consent modal
    Given the owner opens "app.marketplace"
    When the owner submits an unsafe link "http://insecure.example/bad.intochatskill"
    Then the link modal reports a safety error
    When the owner submits an unverified link "https://packages.intochat.os/acme/tampered.intochatskill"
    Then the link modal stays open with a verification error and adds no custom cards
    When the owner submits a signed link "https://packages.intochat.os/acme/jira-sync.intochatskill"
    Then "modal:install-consent" opens listing manifest metadata "Jira Sync", "acme", "2.4.1", and permission "workspace.issues.read"

  Scenario: Install by Link resolves intochat:// links against the local catalog
    Given the owner opens "app.marketplace"
    When the owner submits an unverified link "intochat://does-not-exist"
    Then the link modal stays open with a verification error and adds no custom cards
    When the owner submits an internal catalog link "intochat://github"
    Then "modal:install-consent" opens listing plain-English permissions

  Scenario: Catalog persistence failures keep installed state unchanged and show an error banner
    Given the owner opens "app.marketplace" with a failing catalog store
    When the owner switches to tab "connectors" and clicks Install on "github"
    And the owner clicks "btn:confirm-install"
    Then "github" is not installed and "banner:error" is displayed without "Installed & verified."

  Scenario: Uninstalling a non-built-in package requires explicit confirmation
    Given the owner opens "app.marketplace"
    When the owner switches to tab "connectors" and clicks Install on "github"
    And the owner clicks "btn:confirm-install"
    And the owner clicks Uninstall on "github"
    Then "modal:uninstall-confirm" opens for "GitHub" and "github" remains installed
    When the owner confirms uninstall of "github"
    Then "github" is no longer installed and "banner:undo" is displayed

  Scenario: Store cards and consent dialogs use plain-language trust labels without internal jargon
    Given the owner opens "app.marketplace"
    When the owner switches to tab "connectors" and clicks Install on "community-tinyasr"
    Then "modal:install-consent" opens listing plain-English permissions
    And the rendered view contains no internal architecture jargon
