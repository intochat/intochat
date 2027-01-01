Feature: Day-0 Onboarding UX & v1.7 AI/Voice Settings

  Scenario: User pauses, resumes, and promotes a local model from Settings -> AI & Providers
    Given the owner opens "app.settings" on section "ai"
    When the owner clicks "btn:install:qwen3:8b" and then "btn:pause:qwen3:8b" and "btn:resume:qwen3:8b"
    Then "row:download:qwen3:8b" transitions through Downloading -> Paused -> Downloading -> Ready
    And the owner can bind "qwen3:8b" to Medium (IModelFabric)

  Scenario: Voice Settings displays 0 MB GPU VRAM perception badge and runs latency test
    Given the owner opens "app.settings" on section "voice"
    When the owner selects "parakeet-tdt-0.6b-v3" for STT and "kokoro-82m" for TTS and clicks "btn:test-voice-latency"
    Then the status pill displays measured latency in ms and "0 MB GPU VRAM"
