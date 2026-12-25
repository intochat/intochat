import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'interactive_chat_preview_cards.dart';

export 'interactive_chat_preview_cards.dart';

class ChatApprovalCard extends StatefulWidget {
  const ChatApprovalCard({
    super.key,
    required this.title,
    this.description,
    this.initialFields = const {},
    required this.onApprove,
    required this.onDeny,
    this.autofocus = false,
  });

  final String title;
  final String? description;
  final Map<String, String> initialFields;
  final ValueChanged<Map<String, String>> onApprove;
  final VoidCallback onDeny;
  final bool autofocus;

  @override
  State<ChatApprovalCard> createState() => _ChatApprovalCardState();
}

class _ChatApprovalCardState extends State<ChatApprovalCard> {
  late final Map<String, TextEditingController> _controllers = {
    for (final e in widget.initialFields.entries) e.key: TextEditingController(text: e.value),
  };

  @override
  void dispose() {
    for (final ctrl in _controllers.values) {
      ctrl.dispose();
    }
    super.dispose();
  }

  void _approve() => widget.onApprove({for (final e in _controllers.entries) e.key: e.value.text});

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-approval-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): _approve,
        const SingleActivator(LogicalKeyboardKey.escape): widget.onDeny,
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(children: [
            Icon(LucideIcons.shieldAlert, size: 14, color: c.accent),
            const SizedBox(width: 6),
            Expanded(child: Text(widget.title, style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong))),
          ]),
          if (widget.description != null) ...[
            const SizedBox(height: 4),
            Text(widget.description!, style: UiType.textStyle(12, color: c.textMuted)),
          ],
          for (final entry in _controllers.entries) ...[
            const SizedBox(height: 8),
            Text(entry.key, style: UiType.textStyle(11, color: c.textMuted)),
            const SizedBox(height: 4),
            TextField(
              key: ValueKey('chat-approval-field-${entry.key}'),
              controller: entry.value,
              onSubmitted: (_) => _approve(),
              style: UiType.textStyle(13, color: c.textStrong),
              decoration: InputDecoration(
                isDense: true,
                contentPadding: const EdgeInsets.symmetric(horizontal: 8, vertical: 8),
                border: OutlineInputBorder(borderRadius: BorderRadius.circular(UiRadius.input)),
              ),
            ),
          ],
          const SizedBox(height: 10),
          Row(mainAxisAlignment: MainAxisAlignment.end, children: [
            TextButton(key: const ValueKey('chat-approval-deny'), onPressed: widget.onDeny, child: Text('Deny', style: UiType.textStyle(12, color: c.textMuted))),
            FilledButton(key: const ValueKey('chat-approval-approve'), onPressed: _approve, child: Text('Approve', style: UiType.textStyle(12, weight: FontWeight.w600, color: c.surfacePage))),
          ]),
        ],
      ),
    );
  }
}

class ChatChoiceCard extends StatefulWidget {
  const ChatChoiceCard({super.key, required this.title, required this.options, required this.onSelect, this.autofocus = false});
  final String title;
  final List<String> options;
  final ValueChanged<String> onSelect;
  final bool autofocus;

  @override
  State<ChatChoiceCard> createState() => _ChatChoiceCardState();
}

class _ChatChoiceCardState extends State<ChatChoiceCard> {
  int _selected = 0;

  void _move(int delta) {
    if (widget.options.isEmpty) return;
    setState(() => _selected = (_selected + delta).clamp(0, widget.options.length - 1));
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-choice-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.arrowDown): () => _move(1),
        const SingleActivator(LogicalKeyboardKey.arrowUp): () => _move(-1),
        const SingleActivator(LogicalKeyboardKey.enter): () {
          if (widget.options.isNotEmpty) widget.onSelect(widget.options[_selected]);
        },
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(widget.title, style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong)),
          const SizedBox(height: 8),
          for (var i = 0; i < widget.options.length; i++)
            GestureDetector(
              key: ValueKey('chat-choice-option-$i'),
              onTap: () {
                setState(() => _selected = i);
                widget.onSelect(widget.options[i]);
              },
              child: Container(
                margin: const EdgeInsets.only(bottom: 4),
                padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
                decoration: BoxDecoration(
                  color: i == _selected ? c.accentTint : c.surfaceSunk,
                  borderRadius: BorderRadius.circular(UiRadius.input),
                  border: Border.all(color: i == _selected ? c.accent : c.borderHairline),
                ),
                child: Text(widget.options[i], style: UiType.textStyle(12, color: c.textStrong)),
              ),
            ),
        ],
      ),
    );
  }
}

class ChatCredentialRequestCard extends StatefulWidget {
  const ChatCredentialRequestCard({super.key, required this.title, this.serviceName, this.fieldLabel = 'Secret', required this.onSubmit, this.onCancel, this.autofocus = false});
  final String title;
  final String? serviceName;
  final String fieldLabel;
  final ValueChanged<String> onSubmit;
  final VoidCallback? onCancel;
  final bool autofocus;

  @override
  State<ChatCredentialRequestCard> createState() => _ChatCredentialRequestCardState();
}

class _ChatCredentialRequestCardState extends State<ChatCredentialRequestCard> {
  final _controller = TextEditingController();
  bool _submitted = false;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _submit() {
    final secret = _controller.text;
    if (secret.isEmpty) return;
    _controller.clear();
    setState(() => _submitted = true);
    widget.onSubmit(secret);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-credential-card'),
      autofocus: widget.autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): _submit,
        const SingleActivator(LogicalKeyboardKey.escape): () => widget.onCancel?.call(),
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(children: [
            Icon(LucideIcons.keyRound, size: 14, color: c.accent),
            const SizedBox(width: 6),
            Expanded(child: Text(widget.title, style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong))),
          ]),
          const SizedBox(height: 8),
          if (_submitted)
            Text('Stored securely (never echoed)', key: const ValueKey('chat-credential-submitted'), style: UiType.textStyle(12, color: c.done))
          else ...[
            TextField(
              key: const ValueKey('chat-credential-input'),
              controller: _controller,
              obscureText: true,
              enableSuggestions: false,
              autocorrect: false,
              onSubmitted: (_) => _submit(),
              style: UiType.textStyle(13, color: c.textStrong),
              decoration: InputDecoration(isDense: true, hintText: widget.fieldLabel, border: OutlineInputBorder(borderRadius: BorderRadius.circular(UiRadius.input))),
            ),
            const SizedBox(height: 8),
            Align(
              alignment: Alignment.centerRight,
              child: FilledButton(key: const ValueKey('chat-credential-submit'), onPressed: _submit, child: Text('Submit', style: UiType.textStyle(12, weight: FontWeight.w600, color: c.surfacePage))),
            ),
          ],
        ],
      ),
    );
  }
}

class ChatAppInstallCard extends StatelessWidget {
  const ChatAppInstallCard({super.key, required this.appName, this.description, this.installed = false, required this.onInstall, this.onDismiss, this.autofocus = false});
  final String appName;
  final String? description;
  final bool installed;
  final VoidCallback onInstall;
  final VoidCallback? onDismiss;
  final bool autofocus;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return buildCardFrame(
      context: context,
      cardKey: const ValueKey('chat-app-install-card'),
      autofocus: autofocus,
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter): () {
          if (!installed) onInstall();
        },
        const SingleActivator(LogicalKeyboardKey.escape): () => onDismiss?.call(),
      },
      child: Row(children: [
        Icon(LucideIcons.packagePlus, size: 16, color: c.accent),
        const SizedBox(width: 8),
        Expanded(
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(appName, style: UiType.textStyle(13, weight: FontWeight.w600, color: c.textStrong)),
            if (description != null) Text(description!, style: UiType.textStyle(12, color: c.textMuted)),
          ]),
        ),
        FilledButton(key: const ValueKey('chat-app-install-btn'), onPressed: installed ? null : onInstall, child: Text(installed ? 'Installed' : 'Install', style: UiType.textStyle(12, weight: FontWeight.w600, color: c.surfacePage))),
      ]),
    );
  }
}

enum _InteractiveCardKind {
  approval,
  choice,
  credential,
  appInstall,
  changePreview,
  tablePreview,
  chart,
}

const _cardKindLookup = <String, _InteractiveCardKind>{
  'approval': _InteractiveCardKind.approval,
  'choice': _InteractiveCardKind.choice,
  'credential': _InteractiveCardKind.credential,
  'app_install': _InteractiveCardKind.appInstall,
  'change_preview': _InteractiveCardKind.changePreview,
  'table_preview': _InteractiveCardKind.tablePreview,
  'chart': _InteractiveCardKind.chart,
};

Widget? buildInteractiveCardFromEmbed({
  required String title,
  String? subtitle,
  String? payloadJson,
  ValueChanged<Map<String, String>>? onApprove,
  VoidCallback? onDeny,
  ValueChanged<String>? onChoice,
  ValueChanged<String>? onCredentialSubmit,
  VoidCallback? onInstallApp,
  VoidCallback? onApplyChange,
  ValueChanged<int>? onSelectTableRow,
  ValueChanged<String>? onSelectChartBar,
}) {
  if (payloadJson == null || payloadJson.trim().isEmpty) return null;
  final Object? decoded;
  try {
    decoded = jsonDecode(payloadJson);
  } catch (_) {
    return null;
  }
  if (decoded is! Map<String, dynamic>) return null;
  final kind = _cardKindLookup['${decoded['cardType'] ?? decoded['type'] ?? ''}'.trim()];
  return switch (kind) {
    _InteractiveCardKind.approval => ChatApprovalCard(
      title: title,
      description: subtitle,
      initialFields: {for (final e in (decoded['fields'] as Map? ?? const {}).entries) '${e.key}': '${e.value}'},
      onApprove: onApprove ?? (_) {},
      onDeny: onDeny ?? () {},
    ),
    _InteractiveCardKind.choice => ChatChoiceCard(title: title, options: [for (final o in (decoded['options'] as List? ?? const [])) '$o'], onSelect: onChoice ?? (_) {}),
    _InteractiveCardKind.credential => ChatCredentialRequestCard(title: title, serviceName: subtitle, fieldLabel: '${decoded['fieldLabel'] ?? 'Secret'}', onSubmit: onCredentialSubmit ?? (_) {}),
    _InteractiveCardKind.appInstall => ChatAppInstallCard(appName: title, description: subtitle, installed: decoded['installed'] == true, onInstall: onInstallApp ?? () {}),
    _InteractiveCardKind.changePreview => ChatChangePreviewCard(title: title, filePath: subtitle, diffLines: [for (final l in (decoded['diffLines'] as List? ?? const [])) '$l'], onApply: onApplyChange),
    _InteractiveCardKind.tablePreview => ChatTablePreviewCard(
      title: title,
      columns: [for (final col in (decoded['columns'] as List? ?? const [])) '$col'],
      rows: [for (final r in (decoded['rows'] as List? ?? const [])) if (r is List) [for (final cell in r) '$cell']],
      onSelectRow: onSelectTableRow,
    ),
    _InteractiveCardKind.chart => ChatChartCard(
      title: title,
      unit: decoded['unit'] as String?,
      series: {for (final e in (decoded['series'] as Map? ?? const {}).entries) if (e.value is num) '${e.key}': (e.value as num).toDouble()},
      onSelectBar: onSelectChartBar,
    ),
    null => null,
  };
}
