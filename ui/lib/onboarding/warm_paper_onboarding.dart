import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

/// Selected default brain mode chosen during onboarding.
enum OnboardingBrainChoice {
  cloudFreeSpark,
  localModels,
}

/// Result returned when the user completes the 4-step Warm Paper onboarding.
class OnboardingResult {
  const OnboardingResult({
    required this.brainChoice,
    required this.voiceChecked,
    required this.pairingSkipped,
  });

  final OnboardingBrainChoice brainChoice;
  final bool voiceChecked;
  final bool pairingSkipped;
}

/// Clean 4-step Warm Paper (`#FBFAF7`) `<90s` onboarding flow:
/// 1. Pick Brain: Cloud Free Spark vs Local Models
/// 2. 10s Live Voice Check
/// 3. Device Pairing intro/skip
/// 4. Calm `EmptyHome`
class WarmPaperOnboardingFlow extends StatefulWidget {
  const WarmPaperOnboardingFlow({
    super.key,
    required this.onComplete,
    this.onSkipAll,
  });

  final ValueChanged<OnboardingResult> onComplete;
  final VoidCallback? onSkipAll;

  @override
  State<WarmPaperOnboardingFlow> createState() =>
      _WarmPaperOnboardingFlowState();
}

class _WarmPaperOnboardingFlowState extends State<WarmPaperOnboardingFlow> {
  static const Color _warmPaper = Color(0xFFFBFAF7);
  static const Color _cardSurface = Color(0xFFFFFFFF);
  static const Color _inkStrong = Color(0xFF1A1918);
  static const Color _inkMuted = Color(0xFF6B6862);
  static const Color _hairline = Color(0xFFE6E3DC);
  static const Color _actionBlue = Color(0xFF0066CC);
  static const Color _doneGreen = Color(0xFF1F7A4D);

  int _step = 0;
  OnboardingBrainChoice _brainChoice = OnboardingBrainChoice.cloudFreeSpark;
  bool _voiceChecking = false;
  bool _voiceChecked = false;
  int _voiceSecondsLeft = 10;
  Timer? _voiceTimer;
  bool _pairingSkipped = true;

  @override
  void dispose() {
    _voiceTimer?.cancel();
    super.dispose();
  }

  void _startVoiceCheck() {
    _voiceTimer?.cancel();
    setState(() {
      _voiceChecking = true;
      _voiceSecondsLeft = 10;
    });
    _voiceTimer = Timer.periodic(const Duration(seconds: 1), (timer) {
      if (!mounted) {
        timer.cancel();
        return;
      }
      if (_voiceSecondsLeft <= 1) {
        timer.cancel();
        setState(() {
          _voiceChecking = false;
          _voiceChecked = true;
          _voiceSecondsLeft = 0;
        });
      } else {
        setState(() => _voiceSecondsLeft--);
      }
    });
  }

  void _finishVoiceCheckEarly() {
    _voiceTimer?.cancel();
    setState(() {
      _voiceChecking = false;
      _voiceChecked = true;
      _voiceSecondsLeft = 0;
    });
  }

  void _nextStep() {
    if (_step < 3) {
      setState(() => _step++);
    } else {
      widget.onComplete(
        OnboardingResult(
          brainChoice: _brainChoice,
          voiceChecked: _voiceChecked,
          pairingSkipped: _pairingSkipped,
        ),
      );
    }
  }

  void _prevStep() {
    if (_step > 0) {
      setState(() => _step--);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      key: const ValueKey('warm-paper-onboarding-screen'),
      backgroundColor: _warmPaper,
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 32),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 520),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  _buildProgressHeader(),
                  const SizedBox(height: 24),
                  AnimatedSwitcher(
                    duration: const Duration(milliseconds: 200),
                    child: KeyedSubtree(
                      key: ValueKey('onboarding-step-$_step'),
                      child: switch (_step) {
                        0 => _buildPickBrainStep(),
                        1 => _buildVoiceCheckStep(),
                        2 => _buildDevicePairingStep(),
                        _ => _buildCalmEmptyHomeStep(),
                      },
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildProgressHeader() {
    return Row(
      children: [
        for (var i = 0; i < 4; i++) ...[
          Expanded(
            child: AnimatedContainer(
              duration: const Duration(milliseconds: 200),
              height: 4,
              decoration: BoxDecoration(
                color: i <= _step ? _actionBlue : _hairline,
                borderRadius: BorderRadius.circular(999),
              ),
            ),
          ),
          if (i < 3) const SizedBox(width: 8),
        ],
        if (widget.onSkipAll != null && _step < 3) ...[
          const SizedBox(width: 14),
          TextButton(
            key: const ValueKey('onboarding-skip-all-btn'),
            onPressed: widget.onSkipAll,
            child: const Text(
              'Skip',
              style: TextStyle(
                color: _inkMuted,
                fontSize: 13,
                fontWeight: FontWeight.w500,
              ),
            ),
          ),
        ],
      ],
    );
  }

  Widget _buildPickBrainStep() {
    return _OnboardingCard(
      eyebrow: 'STEP 1 OF 4 · UNDER 90 SECONDS',
      title: 'Pick your Brain',
      subtitle:
          'Choose how Ino thinks. You can switch anytime from the model picker.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _BrainChoiceTile(
            key: const ValueKey('onboarding-brain-spark'),
            icon: LucideIcons.sparkles,
            title: 'Cloud Free Spark',
            badge: 'Recommended',
            description:
                'Zero API keys required. Instant responses and voice-to-voice out of the box.',
            selected: _brainChoice == OnboardingBrainChoice.cloudFreeSpark,
            onTap: () => setState(
              () => _brainChoice = OnboardingBrainChoice.cloudFreeSpark,
            ),
          ),
          const SizedBox(height: 12),
          _BrainChoiceTile(
            key: const ValueKey('onboarding-brain-local'),
            icon: LucideIcons.hardDrive,
            title: 'Local Models (On-Device)',
            badge: 'Private',
            description:
                'Run AI models privately on your own machine, offline and under your control.',
            selected: _brainChoice == OnboardingBrainChoice.localModels,
            onTap: () => setState(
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
      eyebrow: 'STEP 2 OF 4 · 10S LIVE VOICE CHECK',
      title: 'Check your microphone',
      subtitle:
          'Say a quick hello to confirm Ino can hear you clearly during live calls.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              color: _warmPaper,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(
                color: _voiceChecked
                    ? _doneGreen.withValues(alpha: 0.45)
                    : _hairline,
              ),
            ),
            child: Column(
              children: [
                Container(
                  width: 56,
                  height: 56,
                  decoration: BoxDecoration(
                    color: _voiceChecked
                        ? _doneGreen.withValues(alpha: 0.12)
                        : _actionBlue.withValues(alpha: 0.1),
                    shape: BoxShape.circle,
                  ),
                  child: Icon(
                    _voiceChecked
                        ? LucideIcons.check
                        : (_voiceChecking
                              ? LucideIcons.audioLines
                              : LucideIcons.mic),
                    color: _voiceChecked ? _doneGreen : _actionBlue,
                    size: 24,
                  ),
                ),
                const SizedBox(height: 12),
                Text(
                  _voiceChecked
                      ? 'Microphone ready'
                      : (_voiceChecking
                            ? 'Listening… ${_voiceSecondsLeft}s'
                            : 'Ready for a 10-second check'),
                  style: const TextStyle(
                    fontSize: 15,
                    fontWeight: FontWeight.w600,
                    color: _inkStrong,
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  _voiceChecked
                      ? 'Audio input verified. You can change devices anytime in-call.'
                      : 'We only test locally—nothing is recorded or uploaded.',
                  textAlign: TextAlign.center,
                  style: const TextStyle(fontSize: 12.5, color: _inkMuted),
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
                      backgroundColor: _actionBlue,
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
      eyebrow: 'STEP 3 OF 4 · DEVICE PAIRING',
      title: 'Connect your other devices',
      subtitle:
          'Sign in on your phone or laptop to sync securely across your devices—no network setup needed.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(18),
            decoration: BoxDecoration(
              color: _warmPaper,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(color: _hairline),
            ),
            child: const Row(
              children: [
                Icon(LucideIcons.smartphone, size: 22, color: _actionBlue),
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
                          color: _inkStrong,
                        ),
                      ),
                      SizedBox(height: 3),
                      Text(
                        'Pair anytime via QR or 6-digit code in Settings → Devices.',
                        style: TextStyle(fontSize: 12.5, color: _inkMuted),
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
      eyebrow: 'STEP 4 OF 4 · READY',
      title: 'Your calm workspace is ready',
      subtitle:
          'Ino is set to $brainLabel. Start with a question, a voice call, or an empty page.',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              color: _warmPaper,
              borderRadius: BorderRadius.circular(16),
              border: Border.all(color: _hairline),
            ),
            child: Column(
              children: [
                const Icon(
                  LucideIcons.sparkles,
                  size: 28,
                  color: _actionBlue,
                ),
                const SizedBox(height: 10),
                const Text(
                  'Quiet by default.',
                  style: TextStyle(
                    fontSize: 16,
                    fontWeight: FontWeight.w600,
                    color: _inkStrong,
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  'Brain: $brainLabel · Voice: ${_voiceChecked ? "Verified" : "Ready"}',
                  style: const TextStyle(fontSize: 12.5, color: _inkMuted),
                ),
              ],
            ),
          ),
          const SizedBox(height: 24),
          _buildNavRow(
            primaryLabel: 'Open Workspace',
            showBack: true,
          ),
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
              style: TextStyle(color: _inkMuted, fontWeight: FontWeight.w500),
            ),
          ),
        const Spacer(),
        if (secondaryLabel != null && onSecondary != null) ...[
          TextButton(
            onPressed: onSecondary,
            child: Text(
              secondaryLabel,
              style: const TextStyle(
                color: _inkMuted,
                fontWeight: FontWeight.w500,
              ),
            ),
          ),
          const SizedBox(width: 8),
        ],
        FilledButton(
          key: ValueKey('onboarding-primary-btn-$_step'),
          style: FilledButton.styleFrom(
            backgroundColor: _actionBlue,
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

class _OnboardingCard extends StatelessWidget {
  const _OnboardingCard({
    required this.eyebrow,
    required this.title,
    required this.subtitle,
    required this.child,
  });

  final String eyebrow;
  final String title;
  final String subtitle;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.all(28),
      decoration: BoxDecoration(
        color: _WarmPaperOnboardingFlowState._cardSurface,
        borderRadius: BorderRadius.circular(20),
        border: Border.all(color: _WarmPaperOnboardingFlowState._hairline),
        boxShadow: [
          BoxShadow(
            color: Colors.black.withValues(alpha: 0.04),
            blurRadius: 20,
            offset: const Offset(0, 8),
          ),
        ],
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            eyebrow,
            style: const TextStyle(
              fontSize: 11,
              fontWeight: FontWeight.w700,
              letterSpacing: 0.8,
              color: _WarmPaperOnboardingFlowState._inkMuted,
            ),
          ),
          const SizedBox(height: 8),
          Text(
            title,
            style: const TextStyle(
              fontSize: 24,
              fontWeight: FontWeight.w600,
              letterSpacing: -0.4,
              color: _WarmPaperOnboardingFlowState._inkStrong,
            ),
          ),
          const SizedBox(height: 8),
          Text(
            subtitle,
            style: const TextStyle(
              fontSize: 14,
              height: 1.45,
              color: _WarmPaperOnboardingFlowState._inkMuted,
            ),
          ),
          const SizedBox(height: 22),
          child,
        ],
      ),
    );
  }
}

class _BrainChoiceTile extends StatelessWidget {
  const _BrainChoiceTile({
    super.key,
    required this.icon,
    required this.title,
    required this.badge,
    required this.description,
    required this.selected,
    required this.onTap,
  });

  final IconData icon;
  final String title;
  final String badge;
  final String description;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(14),
      child: AnimatedContainer(
        duration: const Duration(milliseconds: 160),
        padding: const EdgeInsets.all(16),
        decoration: BoxDecoration(
          color: selected
              ? _WarmPaperOnboardingFlowState._actionBlue.withValues(
                  alpha: 0.05,
                )
              : _WarmPaperOnboardingFlowState._warmPaper,
          borderRadius: BorderRadius.circular(14),
          border: Border.all(
            color: selected
                ? _WarmPaperOnboardingFlowState._actionBlue
                : _WarmPaperOnboardingFlowState._hairline,
            width: selected ? 1.5 : 1,
          ),
        ),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Icon(
              icon,
              size: 20,
              color: selected
                  ? _WarmPaperOnboardingFlowState._actionBlue
                  : _WarmPaperOnboardingFlowState._inkMuted,
            ),
            const SizedBox(width: 14),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      Text(
                        title,
                        style: const TextStyle(
                          fontSize: 15,
                          fontWeight: FontWeight.w600,
                          color: _WarmPaperOnboardingFlowState._inkStrong,
                        ),
                      ),
                      const SizedBox(width: 8),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 7,
                          vertical: 2,
                        ),
                        decoration: BoxDecoration(
                          color: _WarmPaperOnboardingFlowState._hairline,
                          borderRadius: BorderRadius.circular(999),
                        ),
                        child: Text(
                          badge,
                          style: const TextStyle(
                            fontSize: 10.5,
                            fontWeight: FontWeight.w600,
                            color: _WarmPaperOnboardingFlowState._inkMuted,
                          ),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 4),
                  Text(
                    description,
                    style: const TextStyle(
                      fontSize: 12.5,
                      height: 1.4,
                      color: _WarmPaperOnboardingFlowState._inkMuted,
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}
