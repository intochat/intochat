import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

typedef RememberThisSubmit = void Function(
  String subject,
  String text,
  String kind,
  String scope,
);

/// Opt-in memory confirmation card shown after a turn proposes a durable fact or rule.
class RememberThisCard extends StatefulWidget {
  const RememberThisCard({
    super.key,
    required this.subject,
    required this.text,
    this.kind = 'fact',
    this.scope = 'owner',
    required this.onRemember,
    required this.onDismiss,
  });

  final String subject;
  final String text;
  final String kind;
  final String scope;
  final RememberThisSubmit onRemember;
  final VoidCallback onDismiss;

  @override
  State<RememberThisCard> createState() => _RememberThisCardState();
}

class _RememberThisCardState extends State<RememberThisCard> {
  late final TextEditingController _subjectController;
  late final TextEditingController _textController;
  late String _kind;
  late String _scope;
  bool _editing = false;

  @override
  void initState() {
    super.initState();
    _subjectController = TextEditingController(text: widget.subject);
    _textController = TextEditingController(text: widget.text);
    _kind = widget.kind;
    _scope = widget.scope;
  }

  @override
  void dispose() {
    _subjectController.dispose();
    _textController.dispose();
    super.dispose();
  }

  void _submit() {
    final subject = _subjectController.text.trim();
    final text = _textController.text.trim();
    widget.onRemember(
      subject.isEmpty ? widget.subject : subject,
      text.isEmpty ? widget.text : text,
      _kind,
      _scope,
    );
  }

  KeyEventResult _handleKey(FocusNode _, KeyEvent event) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    final key = event.logicalKey;
    if (key == LogicalKeyboardKey.escape) {
      widget.onDismiss();
      return KeyEventResult.handled;
    }
    if (!_editing && key == LogicalKeyboardKey.keyE) {
      setState(() => _editing = true);
      return KeyEventResult.handled;
    }
    if (!_editing &&
        (key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter)) {
      _submit();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  Widget _buildMetaChip(UiColors c, String label) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
    decoration: BoxDecoration(
      color: c.surfaceCard,
      borderRadius: BorderRadius.circular(UiRadius.xs),
      border: Border.all(color: c.borderHairline),
    ),
    child: Text(label, style: UiType.tabularStyle(11, color: c.textMuted)),
  );

  Widget _buildHeader(UiColors c) => Row(
    children: [
      Icon(LucideIcons.brain, size: 14, color: c.accent),
      const SizedBox(width: 6),
      Text(
        'Remember this?',
        style: UiType.textStyle(
          12.5,
          weight: FontWeight.w600,
          color: c.textBody,
        ),
      ),
      const SizedBox(width: 8),
      _buildMetaChip(c, _kind),
      const SizedBox(width: 4),
      _buildMetaChip(c, _scope),
      const Spacer(),
      Text(
        'Enter · E · Esc',
        style: UiType.tabularStyle(11, color: c.textMuted),
      ),
    ],
  );

  Widget _buildBody(UiColors c) {
    if (!_editing) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            _subjectController.text,
            style: UiType.textStyle(
              13,
              weight: FontWeight.w600,
              color: c.textBody,
            ),
          ),
          const SizedBox(height: 2),
          Text(
            _textController.text,
            style: UiType.textStyle(12.5, color: c.textMuted, height: 1.4),
          ),
        ],
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        TextField(
          key: const ValueKey('remember-this-subject-field'),
          controller: _subjectController,
          decoration: const InputDecoration(
            labelText: 'Subject',
            isDense: true,
          ),
          onSubmitted: (_) => _submit(),
        ),
        const SizedBox(height: 6),
        TextField(
          key: const ValueKey('remember-this-text-field'),
          controller: _textController,
          decoration: const InputDecoration(labelText: 'Memory', isDense: true),
          maxLines: 2,
          onSubmitted: (_) => _submit(),
        ),
      ],
    );
  }

  Widget _buildActions(UiColors c) => Row(
    mainAxisAlignment: MainAxisAlignment.end,
    children: [
      TextButton(
        key: const ValueKey('remember-this-dismiss'),
        onPressed: widget.onDismiss,
        child: const Text('Dismiss'),
      ),
      const SizedBox(width: 6),
      TextButton(
        key: const ValueKey('remember-this-edit'),
        onPressed: () => setState(() => _editing = !_editing),
        child: Text(_editing ? 'Done editing' : 'Edit'),
      ),
      const SizedBox(width: 6),
      FilledButton(
        key: const ValueKey('remember-this-submit'),
        onPressed: _submit,
        child: const Text('Remember'),
      ),
    ],
  );

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Focus(
      autofocus: true,
      onKeyEvent: _handleKey,
      child: Container(
        key: const ValueKey('chat-remember-this-card'),
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(
          color: c.surfaceElevated,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(color: c.borderHairline),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            _buildHeader(c),
            const SizedBox(height: 8),
            _buildBody(c),
            const SizedBox(height: 10),
            _buildActions(c),
          ],
        ),
      ),
    );
  }
}
