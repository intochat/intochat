import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';

const kRing0CustodyBadge =
    'Ring-0 Vault Custody · Invisible to AI & Transcript';

Future<String?> showSecureCredentialWindow(
  BuildContext context, {
  required String title,
  String? serviceName,
  String fieldLabel = 'Secret',
  required Future<String> Function(String secret) onSeal,
}) {
  return showDialog<String>(
    context: context,
    barrierDismissible: true,
    builder: (dialogContext) => Dialog(
      backgroundColor: UiColors.of(dialogContext).surfaceCard,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(UiRadius.card),
        side: BorderSide(color: UiColors.of(dialogContext).borderHairline),
      ),
      child: SecureCredentialWindow(
        title: title,
        serviceName: serviceName,
        fieldLabel: fieldLabel,
        onSeal: onSeal,
        onSealed: (handle) => Navigator.of(dialogContext).pop(handle),
        onCancel: () => Navigator.of(dialogContext).pop(null),
      ),
    ),
  );
}

class SecureCredentialWindow extends StatefulWidget {
  const SecureCredentialWindow({
    super.key,
    required this.title,
    this.serviceName,
    this.fieldLabel = 'Secret',
    required this.onSeal,
    this.onSealed,
    this.onCancel,
  });

  final String title;
  final String? serviceName;
  final String fieldLabel;
  final Future<String> Function(String secret) onSeal;
  final ValueChanged<String>? onSealed;
  final VoidCallback? onCancel;

  @override
  State<SecureCredentialWindow> createState() => _SecureCredentialWindowState();
}

class _SecureCredentialWindowState extends State<SecureCredentialWindow> {
  final _controller = TextEditingController();
  bool _sealing = false;
  String? _error;

  @override
  void dispose() {
    _controller.clear();
    _controller.dispose();
    super.dispose();
  }

  Future<void> _seal() async {
    final secret = _controller.text;
    if (secret.isEmpty || _sealing) return;
    _controller.clear();
    setState(() {
      _sealing = true;
      _error = null;
    });
    try {
      final handle = await widget.onSeal(secret);
      if (!mounted) return;
      setState(() => _sealing = false);
      widget.onSealed?.call(handle);
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _sealing = false;
        _error = '$e';
      });
    }
  }

  void _cancel() {
    _controller.clear();
    widget.onCancel?.call();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): () => _seal(),
        const SingleActivator(LogicalKeyboardKey.escape): _cancel,
      },
      child: Focus(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 420),
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(16),
            child: Column(
              key: const ValueKey('secure-credential-window'),
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 10,
                    vertical: 6,
                  ),
                  decoration: BoxDecoration(
                    color: c.accentTint,
                    borderRadius: BorderRadius.circular(UiRadius.input),
                    border: Border.all(color: c.accentBorder),
                  ),
                  child: Row(
                    children: [
                      Icon(LucideIcons.shieldCheck, size: 14, color: c.accent),
                      const SizedBox(width: 6),
                      Expanded(
                        child: Text(
                          kRing0CustodyBadge,
                          style: UiType.textStyle(
                            11,
                            weight: FontWeight.w600,
                            color: c.accent,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 12),
                Text(
                  widget.title,
                  style: UiType.textStyle(
                    15,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                if (widget.serviceName != null &&
                    widget.serviceName!.isNotEmpty) ...[
                  const SizedBox(height: 4),
                  Text(
                    widget.serviceName!,
                    style: UiType.textStyle(12, color: c.textMuted),
                  ),
                ],
                const SizedBox(height: 12),
                TextField(
                  key: const ValueKey('secure-credential-input'),
                  controller: _controller,
                  autofocus: true,
                  obscureText: true,
                  enableSuggestions: false,
                  autocorrect: false,
                  onSubmitted: (_) => _seal(),
                  style: UiType.textStyle(13, color: c.textStrong),
                  decoration: InputDecoration(
                    isDense: true,
                    hintText: widget.fieldLabel,
                    border: OutlineInputBorder(
                      borderRadius: BorderRadius.circular(UiRadius.input),
                    ),
                  ),
                ),
                if (_error != null) ...[
                  const SizedBox(height: 8),
                  Text(
                    _error!,
                    key: const ValueKey('secure-credential-error'),
                    style: UiType.textStyle(12, color: c.error),
                  ),
                ],
                const SizedBox(height: 14),
                Wrap(
                  alignment: WrapAlignment.end,
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    TextButton(
                      key: const ValueKey('secure-credential-cancel'),
                      onPressed: _sealing ? null : _cancel,
                      child: Text(
                        'Cancel',
                        style: UiType.textStyle(12, color: c.textMuted),
                      ),
                    ),
                    FilledButton(
                      key: const ValueKey('secure-credential-seal'),
                      onPressed: _sealing ? null : _seal,
                      child: Text(
                        _sealing ? 'Sealing…' : 'Seal in Vault',
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.surfacePage,
                        ),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
