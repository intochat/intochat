part of 'warm_paper_onboarding.dart';

extension _WarmPaperOnboardingSteps on _WarmPaperOnboardingFlowState {
  Widget _buildPickBrainStep() {
    return _OnboardingCard(
      eyebrow: 'STEP 1 OF 4 Â· UNDER 90 SECONDS',
      title: 'Pick your Brain',
      subtitle: 'Choose how Ino thinks. You can switch anytime from the model picker.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _BrainChoiceTile(
            key: const ValueKey('onboarding-brain-spark'),
            icon: LucideIcons.sparkles,
            title: 'Cloud Free Spark',
            badge: 'Recommended',
            description: 'Zero API keys required. Instant responses and voice-to-voice out of the box.',
            selected: _brainChoice == OnboardingBrainChoice.cloudFreeSpark,
            onTap: () => _rebuild(
              () => _brainChoice = OnboardingBrainChoice.cloudFreeSpark,
            ),
          ),
          const SizedBox(height: 12),
          _BrainChoiceTile(
            key: const ValueKey('onboarding-brain-local'),
            icon: LucideIcons.hardDrive,
            title: 'Local Models (On-Device)',
            badge: 'Private',
            description: 'Run AI models privately on your own machine, offline and under your control.',
            selected: _brainChoice == OnboardingBrainChoice.localModels,
            onTap: () => _rebuild(
              () => _brainChoice = OnboardingBrainChoice.localModels,
            ),
          ),
          const SizedBox(height: 24),
          _buildNavRow(primaryLabel: 'Continue'),
        ],
      ),
    );
  }

  Widget _buildVoiceCheckStep() {
    return _OnboardingCard(
      eyebrow: 'STEP 2 OF 4 Â· 10S LIVE VOICE CHECK',
      title: 'Check your microphone',
      subtitle: 'Say a quick hello to confirm Ino can hear you clearly during live calls.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              color: _WarmPaperOnboardingFlowState._warmPaper,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(
                color: _voiceChecked
                    ? _WarmPaperOnboardingFlowState._doneGreen.withValues(
                        alpha: 0.45,
                      )
                    : _WarmPaperOnboardingFlowState._hairline,
              ),
            ),
            child: Column(
              children: [
                Container(
                  width: 56,
                  height: 56,
                  decoration: BoxDecoration(
                    color: _voiceChecked
                        ? _WarmPaperOnboardingFlowState._doneGreen.withValues(
                            alpha: 0.12,
                          )
                        : _WarmPaperOnboardingFlowState._actionBlue.withValues(
                            alpha: 0.1,
                          ),
                    shape: BoxShape.circle,
                  ),
                  child: Icon(
                    _voiceChecked
                        ? LucideIcons.check
                        : (_voiceChecking
                              ? LucideIcons.audioLines
                              : LucideIcons.mic),
                    color: _voiceChecked
                        ? _WarmPaperOnboardingFlowState._doneGreen
                        : _WarmPaperOnboardingFlowState._actionBlue,
                    size: 24,
                  ),
                ),
                const SizedBox(height: 12),
                Text(
                  _voiceChecked
                      ? 'Microphone ready'
                      : (_voiceChecking
                            ? 'Listeningâ€¦ ${_voiceSecondsLeft}s'
                            : 'Ready for a 10-second check'),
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
                      : 'We only test locallyâ€”nothing is recorded or uploaded.',
                  textAlign: TextAlign.center,
                  style: const TextStyle(
                    fontSize: 12.5,
                    color: _WarmPaperOnboardingFlowState._inkMuted,
                  ),
                ),
                const SizedBox(height: 14),
                if (_voiceChecking)
                  OutlinedButton(
                    key: const ValueKey('onboarding-voice-done-btn'),
                    onPressed: _finishVoiceCheckEarly,
                    child: const Text('Sounds good'),
                  )
                else if (!_voiceChecked)
                  FilledButton.icon(
                    key: const ValueKey('onboarding-voice-start-btn'),
                    style: FilledButton.styleFrom(
                      backgroundColor:
                          _WarmPaperOnboardingFlowState._actionBlue,
                      foregroundColor: Colors.white,
                    ),
                    onPressed: _startVoiceCheck,
                    icon: const Icon(LucideIcons.mic, size: 15),
                    label: const Text('Start 10s Voice Check'),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 24),
          _buildNavRow(
            primaryLabel: _voiceChecked ? 'Continue' : 'Skip for now',
            showBack: true,
          ),
        ],
      ),
    );
  }

  Widget _buildDevicePairingStep() {
    return _OnboardingCard(
      eyebrow: 'STEP 3 OF 4 Â· DEVICE PAIRING',
      title: 'Connect your other devices',
      subtitle: 'Sign in on your phone or laptop to sync securely across your devicesâ€”no network setup needed.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(18),
            decoration: BoxDecoration(
              color: _WarmPaperOnboardingFlowState._warmPaper,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(
                color: _WarmPaperOnboardingFlowState._hairline,
              ),
            ),
            child: const Row(
              children: [
                Icon(
                  LucideIcons.smartphone,
                  size: 22,
                  color: _WarmPaperOnboardingFlowState._actionBlue,
                ),
                SizedBox(width: 14),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Personal Mesh Ready',
                        style: TextStyle(
                          fontSize: 14,
                          fontWeight: FontWeight.w600,
                          color: _WarmPaperOnboardingFlowState._inkStrong,
                        ),
                      ),
                      SizedBox(height: 3),
                      Text(
                        'Pair anytime via QR or 6-digit code in Settings â†’ Devices.',
                        style: TextStyle(
                          fontSize: 12.5,
                          color: _WarmPaperOnboardingFlowState._inkMuted,
                        ),
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 24),
          _buildNavRow(
            primaryLabel: 'Continue',
            onPrimary: () {
              _pairingSkipped = false;
              _nextStep();
            },
            secondaryLabel: 'Skip pairing',
            onSecondary: () {
              _pairingSkipped = true;
              _nextStep();
            },
            showBack: true,
          ),
        ],
      ),
    );
  }

  Widget _buildCalmEmptyHomeStep() {
    final brainLabel = _brainChoice == OnboardingBrainChoice.cloudFreeSpark
        ? 'Cloud Free Spark'
        : 'Local Models';
    return _OnboardingCard(
      eyebrow: 'STEP 4 OF 4 Â· READY',
      title: 'Your calm workspace is ready',
      subtitle:
          'Ino is set to $brainLabel. Start with a question, a voice call, or an empty page.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              color: _WarmPaperOnboardingFlowState._warmPaper,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(
                color: _WarmPaperOnboardingFlowState._hairline,
              ),
            ),
            child: Column(
              children: [
                const Icon(
                  LucideIcons.sparkles,
                  size: 28,
                  color: _WarmPaperOnboardingFlowState._actionBlue,
                ),
                const SizedBox(height: 10),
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
                  'Brain: $brainLabel Â· Voice: ${_voiceChecked ? "Verified" : "Ready"}',
                  style: const TextStyle(
                    fontSize: 12.5,
                    color: _WarmPaperOnboardingFlowState._inkMuted,
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 24),
          _buildNavRow(primaryLabel: 'Open Workspace', showBack: true),
        ],
      ),
    );
  }

  Widget _buildNavRow({
    required String primaryLabel,
    VoidCallback? onPrimary,
    String? secondaryLabel,
    VoidCallback? onSecondary,
    bool showBack = false,
  }) {
    return Row(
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
        if (secondaryLabel != null && onSecondary != null) ...[
          TextButton(
            onPressed: onSecondary,
            child: Text(
              secondaryLabel,
              style: const TextStyle(
                color: _WarmPaperOnboardingFlowState._inkMuted,
                fontWeight: FontWeight.w500,
              ),
            ),
          ),
          const SizedBox(width: 8),
        ],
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
}
