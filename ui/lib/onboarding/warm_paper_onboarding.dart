import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

part 'warm_paper_onboarding_steps.dart';
part 'warm_paper_onboarding_widgets.dart';

class WarmPaperOnboardingFlow extends StatefulWidget {
  const WarmPaperOnboardingFlow({
    super.key,
    required this.onComplete,
    this.onSkipAll,
    this.client,
    this.brainId,
    this.loadOnboardingProbe,
  });

  final ValueChanged<OnboardingResult> onComplete;
  final VoidCallback? onSkipAll;
  final IntoChatOSUiClient? client;
  final String? brainId;
  final Future<OnboardingProbeData> Function()? loadOnboardingProbe;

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
  static const int _totalSteps = 3;

  int _step = 0;
  OnboardingBrainChoice _brainChoice = OnboardingBrainChoice.cloudFreeSpark;
  String? _selectedProviderId;
  bool _loadingProbe = true;
  OnboardingProbeData _probe = const OnboardingProbeData();
  bool _voiceChecking = false;
  bool _voiceChecked = false;
  int _voiceSecondsLeft = 10;
  Timer? _voiceTimer;
  bool _pairingSkipped = true;

  @override
  void initState() {
    super.initState();
    unawaited(_loadProbe());
  }

  Future<void> _loadProbe() async {
    try {
      final data = await _fetchProbe();
      if (!mounted) return;
      setState(() {
        _probe = data;
        _loadingProbe = false;
        _applyProbeDefaultSelection(data);
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _probe = OnboardingProbeData.offlineFallback();
        _loadingProbe = false;
      });
    }
  }

  Future<OnboardingProbeData> _fetchProbe() async {
    if (widget.loadOnboardingProbe case final loader?) {
      return loader().timeout(const Duration(seconds: 4));
    }
    final client = widget.client ?? IntoChatOSUiClient.activeClient;
    final brain = widget.brainId ?? client?.defaultBrainId;
    if (client == null || brain == null || brain.isEmpty) {
      return OnboardingProbeData.offlineFallback();
    }
    final path =
        '/brains/${Uri.encodeComponent(brain)}/devices/onboarding/probe';
    final raw = await client
        .jsonRequest('GET', path)
        .timeout(const Duration(seconds: 4));
    if (raw is! Map) return OnboardingProbeData.offlineFallback();
    return OnboardingProbeData.fromJson(Map<String, dynamic>.from(raw));
  }

  void _applyProbeDefaultSelection(OnboardingProbeData data) {
    final detected = data.detectedSubscriptions;
    if (detected.isNotEmpty) {
      _selectedProviderId ??= detected.first.providerId;
    }
  }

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
    _voiceTimer = Timer.periodic(const Duration(seconds: 1), _onVoiceTick);
  }

  void _onVoiceTick(Timer timer) {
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
      return;
    }
    setState(() => _voiceSecondsLeft--);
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
    if (_step < _totalSteps - 1) {
      setState(() => _step++);
      return;
    }
    widget.onComplete(
      OnboardingResult(
        brainChoice: _brainChoice,
        voiceChecked: _voiceChecked,
        pairingSkipped: _pairingSkipped,
        selectedProviderId: _selectedProviderId,
      ),
    );
  }

  void _prevStep() {
    if (_step > 0) setState(() => _step--);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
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
                _buildAnimatedStep(),
              ],
            ),
          ),
        ),
      ),
    ),
  );

  Widget _buildAnimatedStep() => AnimatedSwitcher(
    duration: const Duration(milliseconds: 200),
    child: KeyedSubtree(
      key: ValueKey('onboarding-step-$_step'),
      child: switch (_step) {
        0 => _buildPickBrainStep(),
        1 => _buildVoiceCheckStep(),
        _ => _buildReadyAndPairingStep(),
      },
    ),
  );

  Widget _buildProgressHeader() {
    return Row(
      children: [
        for (var i = 0; i < _totalSteps; i++) ...[
          Expanded(child: _buildProgressBarSegment(i <= _step)),
          if (i < _totalSteps - 1) const SizedBox(width: 8),
        ],
        if (widget.onSkipAll != null && _step < _totalSteps - 1)
          _buildSkipAllButton(),
      ],
    );
  }

  Widget _buildProgressBarSegment(bool active) => AnimatedContainer(
    duration: const Duration(milliseconds: 200),
    height: 4,
    decoration: BoxDecoration(
      color: active ? _actionBlue : _hairline,
      borderRadius: BorderRadius.circular(999),
    ),
  );

  Widget _buildSkipAllButton() => Padding(
    padding: const EdgeInsets.only(left: 14),
    child: TextButton(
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
  );

  void _rebuild(VoidCallback fn) => setState(fn);
}
