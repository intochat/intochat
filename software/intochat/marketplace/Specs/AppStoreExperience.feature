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
    When the owner submits a signed link "https://packages.intochat.os/acme/jira-sync.intochatskill"
    Then "modal:install-consent" opens listing plain-English permissions
