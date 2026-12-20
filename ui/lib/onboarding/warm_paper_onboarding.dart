import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

part 'warm_paper_onboarding_steps.dart';
part 'warm_paper_onboarding_widgets.dart';

enum OnboardingBrainChoice { cloudFreeSpark, localModels }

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
  static const Color _warmPaper = IcSemantic.surfacePage;
  static const Color _cardSurface = IcSemantic.surfaceCard;
  static const Color _inkStrong = IcSemantic.inkStrong;
  static const Color _inkMuted = IcSemantic.inkMuted;
  static const Color _hairline = IcSemantic.borderHairline;
  static const Color _actionBlue = IcSemantic.accentPrimary;
  static const Color _doneGreen = IcSemantic.statusDone;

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


  void _rebuild(VoidCallback fn) => setState(fn);
}
