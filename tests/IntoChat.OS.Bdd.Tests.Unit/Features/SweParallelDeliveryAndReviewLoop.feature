Feature: Software Engineering Parallel Delivery And Adversarial Review Loop
  Scrum Master schedules unblocked stories with strictly disjoint OwnedPaths across parallel worker lanes
  while holding dependent or overlapping stories, and Developer workers iterate through Build, Review, and Fix
  up to 3 rounds before transitioning persistent failures cleanly to Blocked.

  Scenario: Zero-overlap parallel WIP scheduler dispatches unblocked disjoint stories and holds dependent or overlapping stories
    Given a fresh Software Engineering test environment with scrum master active
    When refined milestone "weathernews-mvp" stories "WN-1" for "WeatherNews.Api/", "WN-2" for "WeatherNews.Web/", and "WN-3" depending on "WN-1,WN-2" for "WeatherNews.Tests/" arrive
    Then swe scrum master creates integration branch "milestone/weathernews-mvp" on DevBox
    And swe scrum master dispatches "WN-1" and "WN-2" in parallel worker lanes 1 and 2 with status "Assigned to Agent" while holding "WN-3" in "Todo"
    When overlapping refined stories "WN-4" for "Shared/Models/" and "WN-5" for "Shared/Models/Dto/" arrive on milestone "shared-mvp"
    Then swe scrum master never dispatches "WN-4" and "WN-5" simultaneously
    When story "WN-1" opens a verified PR onto "milestone/weathernews-mvp"
    Then story "WN-3" remains held in "Todo" until all upstream dependencies land
    When story "WN-2" opens a verified PR onto "milestone/weathernews-mvp"
    Then swe scrum master unblocks and dispatches dependent story "WN-3"

  Scenario: Iterative build-review-fix loop converges within 3 rounds and transitions persistent failures to Blocked
    Given a fresh Software Engineering test environment with developer pool active
    And adversarial code review rejects round 1 with "[BLOCKING] Add null guard to endpoint handler" and approves round 2
    When story "WN-10" is dispatched to developer lane 1 on "milestone/weathernews-mvp" with OwnedPaths "WeatherNews.Api/"
    Then swe developer iterates to review round 2, updates IDiffControl to Passed, commits inside "WeatherNews.Api/", and emits StoryPrOpened
    Given dotnet test fails across all 3 review rounds for story "WN-11"
    When story "WN-11" is dispatched to developer lane 2 on "milestone/weathernews-mvp" with OwnedPaths "WeatherNews.Web/"
    Then swe developer stops after 3 review rounds and transitions Linear issue "WN-11" to "Blocked"
