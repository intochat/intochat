Feature: In-Process ONNX Perception on CPU with 0 MB GPU VRAM
  Scenario: ArcticEmbedOnnxProvider enforces Matryoshka truncation, L2 normalization, dimension clamping, and unhydrated zero vectors with zero GPU VRAM
    Given an in-process ArcticEmbedOnnxProvider configured for CPU execution
    When embedding test inputs across Matryoshka and clamped dimensions
    Then unhydrated embeddings return zero vectors, Matryoshka truncation excludes dimensions above 256 before L2 normalization, dimensions clamp to 32 through 768, and 0 MB GPU VRAM is allocated

  Scenario: Voice barge-in cancels active TTS synthesis immediately
    Given an active CascadedTalkPipeline streaming Kokoro-82M audio
    When Silero VAD detects new user speech
    Then the active TTS stream is cancelled immediately without emitting extra audio chunks and STT begins capturing the new utterance
