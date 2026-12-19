import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../src/core/ui_client.dart' show UiRequestException;
import '../src/nodes/controls/form_view.dart' show secretStoreFailureText;

/// The shell's `pin-vault` Secret Custody sheet for `os://window/secure`:
/// works identically in the browser and on desktop because the secret goes
/// straight to the vault through [store] and only its `secret://` reference is kept.
class SecretVaultSheet extends StatefulWidget {
  const SecretVaultSheet({
    super.key,
    required this.store,
    this.initialName,
    this.initialLabel,
    this.onClaimRequired,
  });

  final SecretStore store;
  final String? initialName;
  final String? initialLabel;

  /// Called when the vault answers that this guest brain must be saved first.
  final VoidCallback? onClaimRequired;

  @override
  State<SecretVaultSheet> createState() => _SecretVaultSheetState();
}

class _SecretVaultSheetState extends State<SecretVaultSheet> {
  late final TextEditingController _name = TextEditingController(
    text: widget.initialName ?? '',
  );
  late final TextEditingController _label = TextEditingController(
    text: widget.initialLabel ?? '',
  );
  final TextEditingController _value = TextEditingController();
  String? _error;
  String? _saved;
  bool _busy = false;
  bool _claimRequired = false;

  @override
  void dispose() {
    _name.dispose();
    _label.dispose();
    _value.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final name = _name.text.trim();
    final value = _value.text;
    if (name.isEmpty || value.isEmpty) {
      setState(() => _error = 'Name the secret and type its value.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
      _claimRequired = false;
    });
    try {
      final label = _label.text.trim().isEmpty ? name : _label.text.trim();
      final reference = await widget.store(name, label, value);
      // The sheet may have closed while the vault answered.
      if (!mounted) return;
      _value.clear();
      setState(() {
        _busy = false;
        _saved = reference;
      });
    } on Object catch (error) {
      if (!mounted) return;
      final requiresClaim =
          error is UiRequestException && error.statusCode == 428;
      setState(() {
        _busy = false;
        _claimRequired = requiresClaim;
        _error = secretStoreFailureText(error);
      });
      if (requiresClaim) {
        widget.onClaimRequired?.call();
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final secretName = _name.text.trim();
    final showEmptyIllustration =
        secretName.isEmpty && _saved == null && _error == null;

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 520, maxHeight: 540),
      child: Container(
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.panel),
          border: Border.all(color: c.borderHairline),
        ),
        clipBehavior: Clip.antiAlias,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            // Secure custody band (DESIGN.md §15.5)
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 10),
              color: c.surfaceInk,
              child: Row(
                children: [
                  SvgPicture.asset(
                    'assets/icons/pin_vault_shield.svg',
                    width: 20,
                    height: 20,
                    colorFilter: ColorFilter.mode(c.onInk, BlendMode.srcIn),
                    semanticsLabel: 'PIN vault custody shield',
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'Only you see this window. Ino and sessions only receive a sealed reference.',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: c.onInk,
                        height: 1.35,
                      ),
                    ),
                  ),
                  const SizedBox(width: 8),
                  const UiLottie(
                    asset: 'assets/lottie/vault_lock.json',
                    width: 28,
                    height: 28,
                    fallbackIcon: 'lock',
                    semanticsLabel: 'PIN vault seal animation',
                  ),
                ],
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 16, 16, 10),
              child: Row(
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'Secret Vault',
                          style: UiType.displayStyle(
                            20,
                            weight: FontWeight.w700,
                            color: c.textStrong,
                          ),
                        ),
                        const SizedBox(height: 2),
                        Text(
                          'Sealed in your personal pin-vault. Apps only ever see a reference.',
                          style: UiType.textStyle(
                            13,
                            color: c.textMuted,
                            height: 1.35,
                          ),
                        ),
                      ],
                    ),
                  ),
                  UiMixIconButton(
                    icon: LucideIcons.x,
                    tooltip: 'Close',
                    onPressed: () => Navigator.of(context).maybePop(),
                  ),
                ],
              ),
            ),
            Container(height: 1, color: c.borderHairline),
            Flexible(
              child: SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(24, 14, 24, 16),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    if (showEmptyIllustration) ...[
                      Center(
                        child: Padding(
                          padding: const EdgeInsets.only(bottom: 12),
                          child: SvgPicture.asset(
                            'assets/illustrations/empty_vault.svg',
                            width: 144,
                            height: 96,
                            semanticsLabel: 'Empty Secret Vault illustration',
                          ),
                        ),
                      ),
                    ] else ...[
                      UiVaultCustodyPrompt(
                        title: _saved != null
                            ? 'Secret sealed in vault'
                            : 'Human pin-vault custody',
                        description: _claimRequired
                            ? 'Claim this guest brain to permanently seal secrets in your personal vault.'
                            : 'Values are sealed locally and referenced as secret:// handles.',
                        secretName: secretName.isNotEmpty ? secretName : null,
                        isUnlocked: _saved != null,
                        busy: _busy,
                        errorMessage: _error,
                        onClaimPin: _claimRequired
                            ? widget.onClaimRequired
                            : null,
                      ),
                      const SizedBox(height: 14),
                    ],
                    UiMixField(
                      fieldKey: const ValueKey('secret_vault_name'),
                      label: 'Name',
                      placeholder: 'e.g. openai',
                      controller: _name,
                      enabled: !_busy,
                      tabularFigures: true,
                      onChanged: (_) => setState(() {}),
                    ),
                    const SizedBox(height: 10),
                    UiMixField(
                      fieldKey: const ValueKey('secret_vault_label'),
                      label: 'Label (optional)',
                      placeholder: 'Human-readable description',
                      controller: _label,
                      enabled: !_busy,
                    ),
                    const SizedBox(height: 10),
                    UiMixField(
                      fieldKey: const ValueKey('secret_vault_value'),
                      label: 'Secret value',
                      placeholder: 'Paste API key or token',
                      controller: _value,
                      secret: true,
                      autocorrect: false,
                      enabled: !_busy,
                      error: showEmptyIllustration ? _error : null,
                      onSubmitted: (_) => _busy ? null : _save(),
                    ),
                    if (_saved case final String reference) ...[
                      const SizedBox(height: 12),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 12,
                          vertical: 10,
                        ),
                        decoration: BoxDecoration(
                          color: c.doneBg,
                          borderRadius: BorderRadius.circular(tokens.sm),
                          border: Border.all(
                            color: c.done.withValues(alpha: 0.35),
                          ),
                        ),
                        child: Row(
                          children: [
                            Icon(
                              LucideIcons.circleCheck,
                              size: 16,
                              color: c.done,
                            ),
                            const SizedBox(width: 8),
                            Expanded(
                              child: SelectableText(
                                'Saved as $reference',
                                key: const ValueKey('secret_vault_saved'),
                                style: UiType.codeStyle(
                                  12.5,
                                  color: c.textStrong,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
            Container(height: 1, color: c.borderHairline),
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 12, 24, 14),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  UiMixButton.preset(
                    label: 'Close',
                    style: UiMixButtonStyle.secondary,
                    allowEllipsis: false,
                    onPressed: () => Navigator.of(context).maybePop(),
                  ),
                  const SizedBox(width: 8),
                  UiMixButton.preset(
                    key: const ValueKey('secret_vault_save'),
                    label: _busy ? 'Sealing…' : 'Save to vault',
                    iconData: LucideIcons.lock,
                    style: UiMixButtonStyle.primary,
                    loading: _busy,
                    allowEllipsis: false,
                    onPressed: _busy ? null : _save,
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
