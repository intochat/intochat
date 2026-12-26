import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'interactive_chat_preview_cards.dart';

class ChatCredentialRequestCard extends StatefulWidget {
  const ChatCredentialRequestCard({
    super.key,
    required this.title,
    this.serviceName,
    this.fieldLabel = 'Secret',
    required this.onSubmit,
    this.onOpenSecureWindow,
    this.onCancel,
    this.autofocus = false,
  });
  final String title;
  final String? serviceName;
  final String fieldLabel;
  final ValueChanged<String> onSubmit;
  final Future<String?> Function()? onOpenSecureWindow;
  final VoidCallback? onCancel;
  final bool autofocus;

  @override
  State<ChatCredentialRequestCard> createState() =>
      _ChatCredentialRequestCardState();
}

class _ChatCredentialRequestCardState extends State<ChatCredentialRequestCard> {
  final _controller = TextEditingController();
  bool _submitted = false;
  bool _opening = false;

  @override
  void dispose() {
    _controller.clear();
    _controller.dispose();
    super.dispose();
  }

  void _submitInline() {
    final secret = _controller.text;
    if (secret.isEmpty) return;
    _controller.clear();
    setState(() => _submitted = true);
    widget.onSubmit(secret);
  }

  Future<void> _openWindow() async {
    final opener = widget.onOpenSecureWindow;
    if (opener == null || _opening || _submitted) return;
    setState(() => _opening = true);
    final handle = await opener();
    if (!mounted) return;
    setState(() {
      _opening = false;
      if (handle != null && handle.isNotEmpty) _submitted = true;
    });
    if (handle != null && handle.isNotEmpty) widget.onSubmit(handle);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final useWindow = widget.onOpenSecureWindow != null;
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-credential-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): useWindow
            ? () => _openWindow()
            : _submitInline,
        const SingleActivator(LogicalKeyboardKey.escape): () =>
            widget.onCancel?.call(),
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Icon(LucideIcons.keyRound, size: 14, color: c.accent),
              const SizedBox(width: 6),
              Expanded(
                child: Text(
                  widget.title,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
            ],
          ),
          if (widget.serviceName != null && widget.serviceName!.isNotEmpty) ...[
            const SizedBox(height: 4),
            Text(
              widget.serviceName!,
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          ],
          const SizedBox(height: 8),
          if (_submitted)
            Text(
              'Stored securely (never echoed)',
              key: const ValueKey('chat-credential-submitted'),
              style: UiType.textStyle(12, color: c.done),
            )
          else if (useWindow)
            Align(
              alignment: Alignment.centerRight,
              child: FilledButton.icon(
                key: const ValueKey('chat-credential-open-window'),
                onPressed: _opening ? null : _openWindow,
                icon: Icon(
                  LucideIcons.shieldCheck,
                  size: 14,
                  color: c.surfacePage,
                ),
                label: Text(
                  _opening ? 'Opening…' : 'Open Secure Window',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.surfacePage,
                  ),
                ),
              ),
            )
          else ...[
            TextField(
              key: const ValueKey('chat-credential-input'),
              controller: _controller,
              obscureText: true,
              enableSuggestions: false,
              autocorrect: false,
              onSubmitted: (_) => _submitInline(),
              style: UiType.textStyle(13, color: c.textStrong),
              decoration: InputDecoration(
                isDense: true,
                hintText: widget.fieldLabel,
                border: OutlineInputBorder(
                  borderRadius: BorderRadius.circular(UiRadius.input),
                ),
              ),
            ),
            const SizedBox(height: 8),
            Align(
              alignment: Alignment.centerRight,
              child: FilledButton(
                key: const ValueKey('chat-credential-submit'),
                onPressed: _submitInline,
                child: Text(
                  'Submit',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.surfacePage,
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class ChatAppInstallCard extends StatefulWidget {
  const ChatAppInstallCard({
    super.key,
    required this.appName,
    this.description,
    this.permissions = const [],
    this.installed = false,
    required this.onInstall,
    this.onDismiss,
    this.autofocus = false,
  });
  final String appName;
  final String? description;
  final List<String> permissions;
  final bool installed;
  final VoidCallback onInstall;
  final VoidCallback? onDismiss;
  final bool autofocus;

  @override
  State<ChatAppInstallCard> createState() => _ChatAppInstallCardState();
}

class _ChatAppInstallCardState extends State<ChatAppInstallCard> {
  bool _consentAccepted = false;
  bool get _canInstall =>
      !widget.installed && (widget.permissions.isEmpty || _consentAccepted);

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-app-install-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): () {
          if (_canInstall) widget.onInstall();
        },
        const SingleActivator(LogicalKeyboardKey.escape): () =>
            widget.onDismiss?.call(),
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Padding(
                padding: const EdgeInsets.only(top: 2),
                child: Icon(LucideIcons.packagePlus, size: 16, color: c.accent),
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      widget.appName,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    if (widget.description != null)
                      Text(
                        widget.description!,
                        style: UiType.textStyle(12, color: c.textMuted),
                      ),
                  ],
                ),
              ),
            ],
          ),
          if (widget.permissions.isNotEmpty) ...[
            const SizedBox(height: 8),
            Wrap(
              spacing: 6,
              runSpacing: 6,
              children: [
                for (final perm in widget.permissions)
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(UiRadius.input),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Text(
                      perm,
                      style: UiType.textStyle(11, color: c.textMuted),
                    ),
                  ),
              ],
            ),
            if (!widget.installed) ...[
              const SizedBox(height: 8),
              Row(
                children: [
                  Checkbox(
                    key: const ValueKey('chat-app-install-consent'),
                    value: _consentAccepted,
                    visualDensity: VisualDensity.compact,
                    onChanged: (v) =>
                        setState(() => _consentAccepted = v ?? false),
                  ),
                  Expanded(
                    child: Text(
                      'I approve the requested permissions',
                      style: UiType.textStyle(12, color: c.textStrong),
                    ),
                  ),
                ],
              ),
            ],
          ],
          const SizedBox(height: 8),
          Align(
            alignment: Alignment.centerRight,
            child: FilledButton(
              key: const ValueKey('chat-app-install-btn'),
              onPressed: _canInstall ? widget.onInstall : null,
              child: Text(
                widget.installed ? 'Installed' : 'Install',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.surfacePage,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
