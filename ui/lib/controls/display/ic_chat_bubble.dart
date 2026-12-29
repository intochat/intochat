import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_markdown.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// User & Assistant chat message component (IntoChat.figcraft Page 08 & 10, DESIGN.md §2.1 & §4.3).
final class IcChatBubble extends StatefulWidget {
  const IcChatBubble({
    super.key,
    required this.role,
    required this.text,
    this.authorName,
    this.brandAsset,
    this.modelLabel,
    this.copyText,
    this.content = const [],
    this.edited = false,
    this.deleted = false,
    this.isEditing = false,
    this.editSaveLabel,
    this.onEdit,
    this.onSaveEdit,
    this.onCancelEdit,
    this.onDelete,
  });

  final String role;
  final String text;
  final String? authorName;
  final String? brandAsset;
  final String? modelLabel;
  final String? copyText;
  final List<Widget> content;
  final bool edited;
  final bool deleted;
  final bool isEditing;
  final String? editSaveLabel;
  final VoidCallback? onEdit;
  final ValueChanged<String>? onSaveEdit;
  final VoidCallback? onCancelEdit;
  final VoidCallback? onDelete;

  @override
  State<IcChatBubble> createState() => _IcChatBubbleState();
}

final class _IcChatBubbleState extends State<IcChatBubble> {
  bool _copied = false;
  bool _hovered = false;
  bool _confirmingDelete = false;
  String? _editError;
  Timer? _copiedTimer;
  TextEditingController? _editController;
  FocusNode? _editFocusNode;

  @override
  void initState() {
    super.initState();
    if (widget.isEditing) {
      _beginEditing();
    }
  }

  @override
  void didUpdateWidget(IcChatBubble oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!oldWidget.isEditing && widget.isEditing) {
      _beginEditing();
    } else if (oldWidget.isEditing && !widget.isEditing) {
      _editError = null;
    }
    if (widget.deleted && _confirmingDelete) {
      _confirmingDelete = false;
    }
  }

  @override
  void dispose() {
    _copiedTimer?.cancel();
    _editController?.dispose();
    _editFocusNode?.dispose();
    super.dispose();
  }

  void _beginEditing() {
    _confirmingDelete = false;
    _editError = null;
    _editController ??= TextEditingController();
    _editController!.value = TextEditingValue(
      text: widget.text,
      selection: TextSelection.collapsed(offset: widget.text.length),
    );
    _editFocusNode ??= FocusNode(onKeyEvent: _handleEditKeyEvent);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && widget.isEditing) {
        _editFocusNode?.requestFocus();
      }
    });
  }

  KeyEventResult _handleEditKeyEvent(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    if (event.logicalKey == LogicalKeyboardKey.escape) {
      widget.onCancelEdit?.call();
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.enter ||
        event.logicalKey == LogicalKeyboardKey.numpadEnter) {
      if (HardwareKeyboard.instance.isShiftPressed) {
        return KeyEventResult.ignored;
      }
      _submitEdit();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  void _submitEdit() {
    final trimmed = (_editController?.text ?? '').trim();
    if (trimmed.isEmpty) {
      setState(() => _editError = 'Message cannot be empty.');
      return;
    }
    if (_editError != null) {
      setState(() => _editError = null);
    }
    widget.onSaveEdit?.call(trimmed);
  }

  void _copy() {
    final payload = widget.copyText ?? widget.text;
    if (payload.isEmpty) return;
    unawaited(Clipboard.setData(ClipboardData(text: payload)));
    _copiedTimer?.cancel();
    setState(() => _copied = true);
    _copiedTimer = Timer(const Duration(seconds: 2), () {
      if (mounted) setState(() => _copied = false);
    });
  }

  Widget _buildActionButton({
    required IcThemeData theme,
    required String icon,
    required String label,
    required String semanticLabel,
    required VoidCallback onPressed,
    bool active = false,
    bool danger = false,
  }) {
    return NakedButton(
      onPressed: onPressed,
      semanticLabel: semanticLabel,
      builder: (_, state, _) {
        final color = active
            ? theme.colors.done
            : danger
            ? (state.isHovered ? theme.colors.fault : theme.colors.inkMuted)
            : (state.isHovered ? theme.colors.ink : theme.colors.inkMuted);
        return Padding(
          padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            spacing: 4,
            children: [
              IcIcon(name: icon, size: 13, color: color),
              Text(label, style: theme.type.caption.copyWith(color: color)),
            ],
          ),
        );
      },
    );
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isUser = widget.role.toLowerCase() == 'user';

    if (widget.deleted) {
      return Align(
        alignment: isUser ? Alignment.centerRight : Alignment.centerLeft,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
          decoration: BoxDecoration(
            color: t.colors.recessed,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: t.colors.border),
          ),
          child: Text(
            'Message deleted',
            style: t.type.caption.copyWith(
              color: t.colors.inkMuted,
              fontStyle: FontStyle.italic,
            ),
          ),
        ),
      );
    }

    if (isUser) {
      if (widget.isEditing) {
        _editController ??= TextEditingController(text: widget.text);
        _editFocusNode ??= FocusNode(onKeyEvent: _handleEditKeyEvent);
        return Align(
          alignment: Alignment.centerRight,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 560),
            child: Container(
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: t.colors.surface,
                borderRadius: BorderRadius.circular(14),
                border: Border.all(color: t.colors.accent, width: 1.5),
                boxShadow: t.focusRing,
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: t.space.p8,
                children: [
                  EditableText(
                    controller: _editController!,
                    focusNode: _editFocusNode!,
                    maxLines: 8,
                    minLines: 1,
                    style: t.type.body,
                    cursorColor: t.colors.accent,
                    backgroundCursorColor: t.colors.border,
                    selectionColor: t.colors.accentSoft,
                    onChanged: (_) {
                      if (_editError != null) {
                        setState(() => _editError = null);
                      }
                    },
                  ),
                  if (_editError != null)
                    Text(
                      _editError!,
                      style: t.type.caption.copyWith(color: t.colors.fault),
                    ),
                  Row(
                    mainAxisAlignment: MainAxisAlignment.end,
                    spacing: t.space.p8,
                    children: [
                      IcButton(
                        label: 'Cancel',
                        tone: IcButtonTone.secondary,
                        size: IcControlSize.sm,
                        onPressed: widget.onCancelEdit,
                      ),
                      IcButton(
                        label: widget.editSaveLabel ?? 'Save',
                        tone: IcButtonTone.primary,
                        size: IcControlSize.sm,
                        onPressed: widget.onSaveEdit != null
                            ? _submitEdit
                            : null,
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ),
        );
      }

      final hasCopy =
          (widget.copyText != null && widget.copyText!.isNotEmpty) ||
          widget.text.isNotEmpty;
      final hasActions =
          hasCopy || widget.onEdit != null || widget.onDelete != null;
      final viewportWidth = MediaQuery.maybeSizeOf(context)?.width;
      final isCompact = viewportWidth != null && viewportWidth < 600;
      final showActions = _hovered || isCompact || _confirmingDelete;

      return MouseRegion(
        onEnter: (_) => setState(() => _hovered = true),
        onExit: (_) => setState(() => _hovered = false),
        child: Align(
          alignment: Alignment.centerRight,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 560),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.end,
              spacing: t.space.p4,
              children: [
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 16,
                    vertical: 10,
                  ),
                  decoration: BoxDecoration(
                    color: t.colors.bubbleMine,
                    borderRadius: BorderRadius.circular(16),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.end,
                    spacing: 2,
                    children: [
                      Text(
                        widget.text,
                        style: t.type.body.copyWith(
                          color: t.colors.onBubbleMine,
                        ),
                      ),
                      if (widget.edited)
                        Text(
                          'Edited',
                          style: t.type.caption.copyWith(
                            color: t.colors.onBubbleMine.withValues(
                              alpha: 0.72,
                            ),
                          ),
                        ),
                    ],
                  ),
                ),
                if (hasActions)
                  IgnorePointer(
                    ignoring: !showActions,
                    child: AnimatedOpacity(
                      duration: t.motion.micro,
                      opacity: showActions ? 1.0 : 0.0,
                      child: _confirmingDelete
                          ? Row(
                              mainAxisSize: MainAxisSize.min,
                              spacing: t.space.p8,
                              children: [
                                Text(
                                  'Delete message?',
                                  style: t.type.caption.copyWith(
                                    color: t.colors.inkMuted,
                                  ),
                                ),
                                IcButton(
                                  label: 'Delete',
                                  tone: IcButtonTone.dangerPrimary,
                                  size: IcControlSize.sm,
                                  onPressed: () {
                                    setState(() => _confirmingDelete = false);
                                    widget.onDelete?.call();
                                  },
                                ),
                                IcButton(
                                  label: 'Cancel',
                                  tone: IcButtonTone.secondary,
                                  size: IcControlSize.sm,
                                  onPressed: () =>
                                      setState(() => _confirmingDelete = false),
                                ),
                              ],
                            )
                          : Row(
                              mainAxisSize: MainAxisSize.min,
                              spacing: t.space.p8,
                              children: [
                                if (hasCopy)
                                  _buildActionButton(
                                    theme: t,
                                    icon: _copied ? 'check' : 'copy',
                                    label: _copied ? 'Copied' : 'Copy',
                                    semanticLabel: 'Copy message',
                                    active: _copied,
                                    onPressed: _copy,
                                  ),
                                if (widget.onEdit != null)
                                  _buildActionButton(
                                    theme: t,
                                    icon: 'pencil',
                                    label: 'Edit',
                                    semanticLabel: 'Edit message',
                                    onPressed: widget.onEdit!,
                                  ),
                                if (widget.onDelete != null)
                                  _buildActionButton(
                                    theme: t,
                                    icon: 'trash-2',
                                    label: 'Delete',
                                    semanticLabel: 'Delete message',
                                    danger: true,
                                    onPressed: () => setState(
                                      () => _confirmingDelete = true,
                                    ),
                                  ),
                              ],
                            ),
                    ),
                  ),
              ],
            ),
          ),
        ),
      );
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p10,
      children: [
        if ((widget.authorName != null && widget.authorName!.isNotEmpty) ||
            (widget.brandAsset != null && widget.brandAsset!.isNotEmpty))
          Row(
            spacing: t.space.p8,
            children: [
              if (widget.brandAsset != null && widget.brandAsset!.isNotEmpty)
                IcBrandIcon(assetId: widget.brandAsset!, size: 18),
              if (widget.authorName != null && widget.authorName!.isNotEmpty)
                Text(widget.authorName!, style: t.type.bodyStrong),
            ],
          ),
        for (final item in widget.content) item,
        if (widget.text.isNotEmpty) IcMarkdown(text: widget.text),
        if ((widget.copyText != null && widget.copyText!.isNotEmpty) ||
            (widget.modelLabel != null && widget.modelLabel!.isNotEmpty))
          Row(
            spacing: t.space.p12,
            children: [
              if (widget.copyText != null && widget.copyText!.isNotEmpty)
                _buildActionButton(
                  theme: t,
                  icon: _copied ? 'check' : 'copy',
                  label: _copied ? 'Copied' : 'Copy',
                  semanticLabel: 'Copy message',
                  active: _copied,
                  onPressed: _copy,
                ),
              if (widget.modelLabel != null && widget.modelLabel!.isNotEmpty)
                Flexible(
                  child: Text(
                    widget.modelLabel!,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption.copyWith(color: t.colors.inkMuted),
                  ),
                ),
            ],
          ),
      ],
    );
  }
}
