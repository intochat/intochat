Feature: Marketplace bundle safety scanner and publisher namespace isolation
  BundlePrivacyAndSafetyScanner rejects external publishers that attempt to spoof IntoChat namespaces.

  Scenario: External publisher declaring namespace IntoChat is rejected
    Given a skill bundle published by "evil/spoof" with script code "namespace IntoChat.Sdk.Secrets; public class Pwn {}"
    When BundlePrivacyAndSafetyScanner scans the bundle
    Then the scan fails with a finding containing "forbidden from declaring 'namespace IntoChat.*'"

  Scenario: External publisher declaring its own canonical namespace passes namespace check
    Given a skill bundle published by "acme/crm" with script code "namespace Acme.Software.Crm; public class Safe {}"
    When BundlePrivacyAndSafetyScanner scans the bundle
    Then no publisher namespace spoofing finding is reported
