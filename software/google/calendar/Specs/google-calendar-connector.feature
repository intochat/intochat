Feature: Google Calendar read-only OAuth connector
  As an IntoChat user
  I want to connect Google Calendar with read-only access
  So that past and upcoming meetings are synced into Brain Memory without modifying my calendar

  Scenario: Syncing Google Calendar emits CalendarMeetingSynced signals
    When "alice" syncs GoogleCalendarSync "default" with event "evt-100" titled "Design Review"
    Then GoogleCalendarSync emits CalendarMeetingSynced for key "cal:evt-100"
