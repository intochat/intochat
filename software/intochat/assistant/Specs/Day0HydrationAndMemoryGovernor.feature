Feature: Day-0 Progressive Hydration, Crash-Resumable Downloads and VRAM Governor
  Scenario: Mid-download interruption resumes via HTTP Range from 45 percent and verifies SHA-256
    Given a deterministic 256 KiB model artifact served by a resumable HTTP Range server
    When the first download stops at 45 percent and resumes on a fresh downloader instance
    Then the resumed download uses HTTP Range from 45 percent and verifies SHA-256 cleanly

  Scenario: LocalMemoryGovernor evicts previous LLM before loading 14B model on 16GB VRAM
    Given a 16GB VRAM machine with "qwen3:8b" currently loaded
    When a Hard turn requests "qwen3:14b" requiring 9.0 GB VRAM
    Then LocalMemoryGovernor cleanly unloads "qwen3:8b" before starting "qwen3:14b" with zero OOM
