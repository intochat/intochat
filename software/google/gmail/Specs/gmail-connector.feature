Feature: Gmail Connector — Mailbox Sync & Reactive EmailThreadArrived Signals

  Scenario: GmailMailbox syncs threads via SecretHeaderBinding and emits EmailThreadArrived
    When "alice" syncs GmailMailbox "me" with thread "th-1" from "ceo@example.com"
    Then GmailMailbox emits EmailThreadArrived for thread "th-1"
