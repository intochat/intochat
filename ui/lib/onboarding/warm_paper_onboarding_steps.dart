part of 'warm_paper_onboarding.dart';

extension _WarmPaperOnboardingSteps on _WarmPaperOnboardingFlowState {
  Widget _buildPickBrainStep() {
    return _OnboardingCard(
      eyebrow: 'STEP 1 OF 3 · CHOOSE YOUR BRAIN',
      title: 'Pick your Brain',
      subtitle: 'Choose how Ino thinks. We checked your local tools and hardware automatically.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildCloudTile(),
          const SizedBox(height: 12),
          _buildSubscriptionTile(),
          const SizedBox(height: 12),
          _buildLocalModelsTile(),
          const SizedBox(height: 24),
          _buildNavRow(primaryLabel: 'Continue'),
        ],
      ),
    );
  }

  Widget _buildCloudTile() {
    final keysCount = _probe.configuredCloudKeys.length;
    final badge = keysCount > 0 ? '$keysCount BYO key(s)' : 'Recommended';
    return _BrainChoiceTile(
      key: const ValueKey('onboarding-brain-spark'),
      icon: LucideIcons.sparkles,
      title: 'Cloud Free Spark',
      badge: badge,
      description: 'Zero API keys required. Instant responses and voice-to-voice out of the box.',
      selected: _brainChoice == OnboardingBrainChoice.cloudFreeSpark,
      onTap: () => _rebuild(() {
        _brainChoice = OnboardingBrainChoice.cloudFreeSpark;
      }),
    );
  }

  Widget _buildSubscriptionTile() {
    final detected = _probe.detectedSubscriptions;
    final badge = _loadingProbe
        ? 'Checking…'
        : (detected.isNotEmpty ? '${detected.length} Detected' : 'CLI / BYO');
    final names = detected.map((s) => s.displayName).join(', ');
    final description = detected.isNotEmpty
        ? 'Detected: $names. Use your existing subscription without extra setup.'
        : (_probe.isOfflineFallback
              ? 'Connect Claude Code, Codex CLI, or your own API key in Settings.'
              : 'Use Claude Code, Codex CLI, or Antigravity subscriptions.');
    return _BrainChoiceTile(
      key: const ValueKey('onboarding-brain-subscription'),
      icon: LucideIcons.terminal,
      title: 'Subscriptions & CLIs',
      badge: badge,
      description: description,
      selected: _brainChoice == OnboardingBrainChoice.subscriptionCli,
      onTap: () => _rebuild(() {
        _brainChoice = OnboardingBrainChoice.subscriptionCli;
        if (detected.isNotEmpty) {
          _selectedProviderId ??= detected.first.providerId;
        }
      }),
    );
  }

  Widget _buildLocalModelsTile() {
    final badge = _probe.hasLocalOllama ? 'Ollama Ready' : 'Private';
    final hwLabel = _probe.hardware.label;
    return _BrainChoiceTile(
      key: const ValueKey('onboarding-brain-local'),
      icon: LucideIcons.hardDrive,
      title: 'Local Models (On-Device)',
      badge: badge,
      description: 'Run AI models privately on your machine ($hwLabel).',
      selected: _brainChoice == OnboardingBrainChoice.localModels,
      onTap: () => _rebuild(() {
        _brainChoice = OnboardingBrainChoice.localModels;
      }),
    );
  }

  Widget _buildVoiceCheckStep() {
    return _OnboardingCard(
      eyebrow: 'STEP 2 OF 3 · 10S LIVE VOICE CHECK',
      title: 'Check your microphone',
      subtitle: 'Say a quick hello to confirm Ino can hear you clearly during live calls.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildVoiceCheckBox(),
          const SizedBox(height: 24),
          _buildNavRow(
            primaryLabel: _voiceChecked ? 'Continue' : 'Skip for now',
            showBack: true,
          ),
        ],
      ),
    );
  }

  Widget _buildVoiceCheckBox() => Container(
    padding: const EdgeInsets.all(20),
    decoration: BoxDecoration(
      color: _WarmPaperOnboardingFlowState._warmPaper,
      borderRadius: BorderRadius.circular(16),
      border: Border.all(
        color: _voiceChecked
            ? _WarmPaperOnboardingFlowState._doneGreen.withValues(alpha: 0.45)
            : _WarmPaperOnboardingFlowState._hairline,
      ),
    ),
    child: Column(
      children: [
        _buildVoiceIconCircle(),
        const SizedBox(height: 12),
        Text(
          _voiceStatusHeading(),
          style: const TextStyle(
            fontSize: 15,
            fontWeight: FontWeight.w600,
            color: _WarmPaperOnboardingFlowState._inkStrong,
          ),
        ),
        const SizedBox(height: 6),
        Text(
          _voiceChecked
              ? 'Audio input verified. You can change devices anytime in-call.'
              : 'We only test locally—nothing is recorded or uploaded.',
          textAlign: TextAlign.center,
          style: const TextStyle(
            fontSize: 12.5,
            color: _WarmPaperOnboardingFlowState._inkMuted,
          ),
        ),
        const SizedBox(height: 14),
        _buildVoiceActionButton(),
      ],
    ),
  );

  String _voiceStatusHeading() {
    if (_voiceChecked) return 'Microphone ready';
    if (_voiceChecking) return 'Listening… ${_voiceSecondsLeft}s';
    return 'Ready for a 10-second check';
  }

  Widget _buildVoiceIconCircle() => Container(
    width: 56,
    height: 56,
    decoration: BoxDecoration(
      color:
          (_voiceChecked
                  ? _WarmPaperOnboardingFlowState._doneGreen
                  : _WarmPaperOnboardingFlowState._actionBlue)
              .withValues(alpha: 0.12),
      shape: BoxShape.circle,
    ),
    child: Icon(
      _voiceChecked
          ? LucideIcons.check
          : (_voiceChecking ? LucideIcons.audioLines : LucideIcons.mic),
      color: _voiceChecked
          ? _WarmPaperOnboardingFlowState._doneGreen
          : _WarmPaperOnboardingFlowState._actionBlue,
      size: 24,
    ),
  );

  Widget _buildVoiceActionButton() {
    if (_voiceChecking) {
      return OutlinedButton(
        key: const ValueKey('onboarding-voice-done-btn'),
        onPressed: _finishVoiceCheckEarly,
        child: const Text('Sounds good'),
      );
    }
    if (_voiceChecked) return const SizedBox.shrink();
    return FilledButton.icon(
      key: const ValueKey('onboarding-voice-start-btn'),
      style: FilledButton.styleFrom(
        backgroundColor: _WarmPaperOnboardingFlowState._actionBlue,
        foregroundColor: Colors.white,
      ),
      onPressed: _startVoiceCheck,
      icon: const Icon(LucideIcons.mic, size: 15),
      label: const Text('Start 10s Voice Check'),
    );
  }

  Widget _buildReadyAndPairingStep() {
    final brainLabel = switch (_brainChoice) {
      OnboardingBrainChoice.cloudFreeSpark => 'Cloud Free Spark',
      OnboardingBrainChoice.subscriptionCli => 'Subscriptions & CLIs',
      OnboardingBrainChoice.localModels => 'Local Models',
    };
    return _OnboardingCard(
      eyebrow: 'STEP 3 OF 3 · READY',
      title: 'Your calm workspace is ready',
      subtitle:
          'Ino is set to $brainLabel. Start with a question, a voice call, or an empty page.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildReadySummaryBox(brainLabel),
          const SizedBox(height: 12),
          _buildPairingQuickBox(),
          const SizedBox(height: 24),
          _buildNavRow(
            primaryLabel: 'Open Workspace',
            onPrimary: _nextStep,
            showBack: true,
          ),
        ],
      ),
    );
  }

  Widget _buildReadySummaryBox(String brainLabel) => Container(
    padding: const EdgeInsets.all(18),
    decoration: BoxDecoration(
      color: _WarmPaperOnboardingFlowState._warmPaper,
      borderRadius: BorderRadius.circular(16),
      border: Border.all(color: _WarmPaperOnboardingFlowState._hairline),
    ),
    child: Column(
      children: [
        const Icon(
          LucideIcons.sparkles,
          size: 26,
          color: _WarmPaperOnboardingFlowState._actionBlue,
        ),
        const SizedBox(height: 8),
        const Text(
          'Quiet by default.',
          style: TextStyle(
            fontSize: 16,
            fontWeight: FontWeight.w600,
            color: _WarmPaperOnboardingFlowState._inkStrong,
          ),
        ),
        const SizedBox(height: 4),
        Text(
          'Brain: $brainLabel · Voice: ${_voiceChecked ? "Verified" : "Ready"}',
          style: const TextStyle(
            fontSize: 12.5,
            color: _WarmPaperOnboardingFlowState._inkMuted,
          ),
        ),
      ],
    ),
  );

  Widget _buildPairingQuickBox() => InkWell(
    key: const ValueKey('onboarding-pairing-toggle'),
    borderRadius: BorderRadius.circular(14),
    onTap: () => _rebuild(() => _pairingSkipped = !_pairingSkipped),
    child: Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: _WarmPaperOnboardingFlowState._warmPaper,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: _WarmPaperOnboardingFlowState._hairline),
      ),
      child: Row(
        children: [
          const Icon(
            LucideIcons.smartphone,
            size: 20,
            color: _WarmPaperOnboardingFlowState._actionBlue,
          ),
          const SizedBox(width: 12),
          Expanded(child: _buildPairingCopy()),
          Icon(
            _pairingSkipped ? LucideIcons.circle : LucideIcons.circleCheck,
            size: 18,
            color: _pairingSkipped
                ? _WarmPaperOnboardingFlowState._inkMuted
                : _WarmPaperOnboardingFlowState._doneGreen,
          ),
        ],
      ),
    ),
  );

  Widget _buildPairingCopy() => const Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Text(
        'Personal Mesh Ready',
        style: TextStyle(
          fontSize: 13.5,
          fontWeight: FontWeight.w600,
          color: _WarmPaperOnboardingFlowState._inkStrong,
        ),
      ),
      SizedBox(height: 2),
      Text(
        'Pair another device anytime via QR or code in Settings → Devices.',
        style: TextStyle(
          fontSize: 12,
          color: _WarmPaperOnboardingFlowState._inkMuted,
        ),
      ),
    ],
  );

  Widget _buildNavRow({
    required String primaryLabel,
    VoidCallback? onPrimary,
    bool showBack = false,
  }) => Row(
    children: [
      if (showBack)
        TextButton(
          onPressed: _prevStep,
          child: const Text(
            'Back',
            style: TextStyle(
              color: _WarmPaperOnboardingFlowState._inkMuted,
              fontWeight: FontWeight.w500,
            ),
          ),
        ),
      const Spacer(),
      FilledButton(
        key: ValueKey('onboarding-primary-btn-$_step'),
        style: FilledButton.styleFrom(
          backgroundColor: _WarmPaperOnboardingFlowState._actionBlue,
          foregroundColor: Colors.white,
          padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 12),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(10),
          ),
        ),
        onPressed: onPrimary ?? _nextStep,
        child: Text(
          primaryLabel,
          style: const TextStyle(fontWeight: FontWeight.w600),
        ),
      ),
    ],
  );
}
