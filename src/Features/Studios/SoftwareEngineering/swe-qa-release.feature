Feature: Software Engineering Live Aspire OTel QA & Owner Release Sign-Off
  @qa verifies milestone release branches against Reqnroll BDD suites and live .NET Aspire
  OpenTelemetry traces, blocks release sign-off on any HTTP 500 or error OTel span, and enforces
  [PersonOnly] owner sign-off before merging release/{slug} into main.

  Background:
    Given a clean DigitalBrain TestOS
    And the "into-chat/software-engineering" Experience Pack is installed

  Scenario: Live OTel error span blocks release sign-off and files a QA regression issue
    Given MilestoneReadyForRelease is published for a candidate milestone
    When IAspireHost reports an HTTP 500 error OpenTelemetry span during verification
    Then swe/qa-release blocks ReleaseSignOffRequested
    And files a "[QA Regression]" issue in Linear routed back to @scrum-master

  Scenario: Clean Aspire OTel telemetry requests sign-off and enforces [PersonOnly] release merge
    Given MilestoneReadyForRelease is published and IAspireHost reports Running resources with 0 error OTel spans
    When dotnet test passes with 0 unhandled exceptions
    Then swe/qa-release updates README.md, transitions milestone issues to "Done", and publishes ReleaseSignOffRequested
    And non-person callers are refused when invoking ApproveRelease on app.swe-qa
    And owner invoking ApproveRelease publishes ReleaseApproved and merges release/{slug} into main
