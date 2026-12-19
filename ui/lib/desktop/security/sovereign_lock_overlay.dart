import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Hardware-backed Sovereign Lock & Recovery Screen (#939):
/// When active, `LiveDesktopShell` completely unmounts all workspace `WindowFrame`s,
/// `OsBar`, dock items, and keyboard shortcuts (`Alt+\``, `⌘K`, `Escape`) from both
/// the widget and `Semantics` trees until Owner PIN or FIDO2 security key unlock succeeds!
class SovereignLockOverlay extends StatefulWidget {
  const SovereignLockOverlay({
    super.key,
    required this.controller,
    this.brainLabel,
  });

  final SovereignHardwareController controller;
  final String? brainLabel;

  @override
  State<SovereignLockOverlay> createState() => _SovereignLockOverlayState();
}

class _SovereignLockOverlayState extends State<SovereignLockOverlay> {
  final TextEditingController _pinCtrl = TextEditingController();
  bool _verifying = false;

  @override
  void dispose() {
    _pinCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitPin() async {
    if (_verifying) return;
    setState(() => _verifying = true);
    try {
      final ok = await widget.controller.attemptUnlock(_pinCtrl.text);
      if (!ok && mounted) {
        _pinCtrl.clear();
      }
    } finally {
      if (mounted) setState(() => _verifying = false);
    }
  }

  Future<void> _touchFido2Key() async {
    if (_verifying) return;
    setState(() => _verifying = true);
    try {
      await widget.controller.attemptUnlock('fido2-hardware-assertion');
    } finally {
      if (mounted) setState(() => _verifying = false);
    }
  }

  Future<void> _touchBiometricSensor() async {
    if (_verifying) return;
    setState(() => _verifying = true);
    try {
      await widget.controller.attemptBiometricUnlock();
    } finally {
      if (mounted) setState(() => _verifying = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return ListenableBuilder(
      listenable: widget.controller,
      builder: (context, _) {
        final snap = widget.controller.snapshot;
        final feedback = widget.controller.lockFeedback;
        return Material(
          key: const ValueKey('sovereign-lock-overlay'),
          color: c.surfacePage,
          child: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 380),
              child: Container(
                padding: const EdgeInsets.all(24),
                decoration: BoxDecoration(
                  color: c.surfaceElevated,
                  borderRadius: BorderRadius.circular(tokens.window),
                  border: Border.all(color: c.borderHairline),
                  boxShadow: UiShadows.xl(c),
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    const Center(
                      child: UiLottie(
                        asset: 'assets/lottie/vault_lock.json',
                        width: 44,
                        height: 44,
                        fallbackIcon: 'shield-check',
                        semanticsLabel: 'Sovereign custody lock',
                      ),
                    ),
                    const SizedBox(height: 12),
                    Text(
                      'Sovereign Brain Locked',
                      textAlign: TextAlign.center,
                      style: UiType.displayStyle(
                        20,
                        weight: FontWeight.w800,
                        color: c.textStrong,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      widget.brainLabel != null && widget.brainLabel!.isNotEmpty
                          ? '${widget.brainLabel} · Slot ${snap.activeSlot}'
                          : 'Hardware custody sealed · Clipboard cleared',
                      textAlign: TextAlign.center,
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                    const SizedBox(height: 18),
                    TextField(
                      key: const ValueKey('sovereign-lock-pin-input'),
                      controller: _pinCtrl,
                      obscureText: true,
                      autofocus: true,
                      enabled: !_verifying,
                      onSubmitted: (_) => _submitPin(),
                      decoration: const InputDecoration(
                        labelText: 'Owner PIN / Passphrase',
                        isDense: true,
                      ),
                    ),
                    if (feedback != null && feedback.isNotEmpty) ...[
                      const SizedBox(height: 10),
                      Container(
                        key: const ValueKey('sovereign-lock-error-banner'),
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: c.errorBg,
                          borderRadius: BorderRadius.circular(tokens.sm),
                          border: Border.all(
                            color: c.error.withValues(alpha: 0.4),
                          ),
                        ),
                        child: Text(
                          feedback,
                          style: UiType.textStyle(
                            11.5,
                            weight: FontWeight.w600,
                            color: c.error,
                          ),
                        ),
                      ),
                    ],
                    const SizedBox(height: 14),
                    FilledButton.icon(
                      key: const ValueKey('sovereign-lock-unlock-submit'),
                      onPressed: _verifying ? null : _submitPin,
                      icon: const Icon(LucideIcons.keyRound, size: 15),
                      label: const Text('Unlock Brain'),
                    ),
                    const SizedBox(height: 8),
                    OutlinedButton.icon(
                      key: const ValueKey('sovereign-lock-fido2-button'),
                      onPressed: _verifying ? null : _touchFido2Key,
                      icon: const Icon(
                        LucideIcons.fingerprintPattern,
                        size: 15,
                      ),
                      label: const Text('Touch FIDO2 Security Key'),
                    ),
                    if (snap.biometricUnlockAvailableAfu &&
                        !snap.strongBoxLockdownActive) ...[
                      const SizedBox(height: 8),
                      OutlinedButton.icon(
                        key: const ValueKey('sovereign-lock-biometric-button'),
                        onPressed: _verifying ? null : _touchBiometricSensor,
                        icon: const Icon(
                          LucideIcons.fingerprintPattern,
                          size: 15,
                        ),
                        label: const Text('Unlock with StrongBox Fingerprint'),
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ),
        );
      },
    );
  }
}
