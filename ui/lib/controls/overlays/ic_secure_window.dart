import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_pin_input.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// PIN-Vault modal unlock card with capture-guard support (UI Kit V8 Page 07b).
final class IcSecureWindow extends StatefulWidget {
  const IcSecureWindow({
    super.key,
    this.title = 'Unlock IntoChat PIN-Vault',
    this.subtitle =
        'Enter your 6-digit PIN to unseal API keys & vault secrets.',
    this.pinLength = 6,
    this.pinValue = '',
    this.error,
    this.unlockLabel = 'Unlock Vault',
    this.secureCaptureGuard = false,
    this.onUnlock,
    this.width = 320,
  });

  final String title;
  final String subtitle;
  final int pinLength;
  final String pinValue;
  final String? error;
  final String unlockLabel;
  final bool secureCaptureGuard;
  final ValueChanged<String>? onUnlock;
  final double width;

  @override
  State<IcSecureWindow> createState() => _IcSecureWindowState();
}

final class _IcSecureWindowState extends State<IcSecureWindow> {
  late String _pin = widget.pinValue;

  @override
  void didUpdateWidget(IcSecureWindow old) {
    super.didUpdateWidget(old);
    if (old.pinValue != widget.pinValue) _pin = widget.pinValue;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: widget.width),
      child: Container(
        padding: EdgeInsets.all(t.space.p16),
        decoration: BoxDecoration(
          color: t.colors.surfaceElevated,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.xl,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p12,
          children: [
            Row(
              spacing: t.space.p8,
              children: [
                IcIcon(name: 'lock', size: 15, color: t.colors.inkMuted),
                Expanded(child: Text(widget.title, style: t.type.bodyStrong)),
                if (widget.secureCaptureGuard)
                  const IcBadge(
                    label: 'Capture Guard',
                    icon: 'shield-check',
                    tone: IcStatusTone.accent,
                  ),
              ],
            ),
            Text(widget.subtitle, style: t.type.caption),
            IcPinInput(
              length: widget.pinLength,
              value: _pin,
              masked: true,
              error: widget.error,
              onSubmitted: (v) {
                setState(() => _pin = v);
                widget.onUnlock?.call(v);
              },
            ),
            IcButton(
              label: widget.unlockLabel,
              tone: IcButtonTone.primary,
              expand: true,
              onPressed: widget.onUnlock != null
                  ? () => widget.onUnlock!(_pin)
                  : null,
            ),
          ],
        ),
      ),
    );
  }
}
