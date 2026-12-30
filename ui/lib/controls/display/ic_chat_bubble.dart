import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_markdown.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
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
    this.failed = false,
    this.sending = false,
    this.errorText,
    this.attachments = const [],
    this.actions = const [],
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
  final bool failed;
  final bool sending;
  final String? errorText;
  final List<String> attachments;
  final List<Widget> actions;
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
  bool _actionsFocused = false;
  bool _confirmingDelete = false;
  Timer? _copiedTimer;
  TextEditingController? _editController;
  FocusNode? _editFocusNode;
  String? _editError;

  @override
  void initState() {
    super.initState();
    if (widget.isEditing) {
      _startInlineEditor();
    }
  }

  @override
  void didUpdateWidget(IcChatBubble oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.isEditing && !oldWidget.isEditing) {
      _confirmingDelete = false;
      _startInlineEditor();
    } else if (!widget.isEditing && oldWidget.isEditing) {
      _disposeInlineEditor();
    }
    if (widget.deleted && _confirmingDelete) {
      _confirmingDelete = false;
    }
  }

  @override
  void dispose() {
    _copiedTimer?.cancel();
    _disposeInlineEditor();
    super.dispose();
  }

  void _startInlineEditor() {
    _editController?.dispose();
    _editFocusNode?.dispose();
    _editController = TextEditingController(text: widget.text);
    _editController!.selection = TextSelection.collapsed(
      offset: widget.text.length,
    );
    _editFocusNode = FocusNode(onKeyEvent: _handleEditKey);
    _editError = null;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && widget.isEditing) {
        _editFocusNode?.requestFocus();
      }
    });
  }

  void _disposeInlineEditor() {
    _editController?.dispose();
    _editController = null;
    _editFocusNode?.dispose();
    _editFocusNode = null;
    _editError = null;
  }

  KeyEventResult _handleEditKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    if (event.logicalKey == LogicalKeyboardKey.escape) {
      widget.onCancelEdit?.call();
      return KeyEventResult.handled;
    }
    if (event.logicalKey == LogicalKeyboardKey.enter ||
        event.logicalKey == LogicalKeyboardKey.numpadEnter) {
      if (!HardwareKeyboard.instance.isShiftPressed) {
        _submitEdit();
        return KeyEventResult.handled;
      }
    }
    return KeyEventResult.ignored;
  }

  void _submitEdit() {
    final value = (_editController?.text ?? '').trim();
    if (value.isEmpty) {
      setState(() => _editError = 'Message cannot be empty.');
      return;
    }
    setState(() => _editError = null);
    widget.onSaveEdit?.call(value);
  }

  void _copy() {
    final payload = widget.copyText ?? widget.errorText ?? widget.text;
    if (payload.isEmpty) return;
    unawaited(Clipboard.setData(ClipboardData(text: payload)));
    setState(() => _copied = true);
    _copiedTimer?.cancel();
    _copiedTimer = Timer(const Duration(seconds: 2), () {
      if (mounted) setState(() => _copied = false);
    });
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
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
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
      return _buildUserBubble(context, t);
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
        if (widget.actions.isNotEmpty)
          Wrap(
            spacing: t.space.p8,
            runSpacing: t.space.p6,
            children: widget.actions,
          ),
        if ((widget.copyText != null && widget.copyText!.isNotEmpty) ||
            (widget.errorText != null && widget.errorText!.isNotEmpty) ||
            (widget.modelLabel != null && widget.modelLabel!.isNotEmpty))
          Row(
            spacing: t.space.p12,
            children: [
              if ((widget.copyText != null && widget.copyText!.isNotEmpty) ||
                  (widget.errorText != null && widget.errorText!.isNotEmpty))
                _buildCopyButton(t),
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

  Widget _buildUserBubble(BuildContext context, IcThemeData t) {
    final isPending = widget.failed || widget.sending;
    final hasHoverActions =
        !isPending &&
        !widget.isEditing &&
        ((widget.copyText != null && widget.copyText!.isNotEmpty) ||
            widget.onEdit != null ||
            widget.onDelete != null);
    final isCompact = MediaQuery.sizeOf(context).width < 700;
    final showActions =
        _hovered || _actionsFocused || isCompact || _confirmingDelete;

    return Align(
      alignment: Alignment.centerRight,
      child: MouseRegion(
        onEnter: (_) => setState(() => _hovered = true),
        onExit: (_) => setState(() => _hovered = false),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.end,
            spacing: t.space.p6,
            children: [
              if (widget.isEditing)
                _buildInlineEditor(t)
              else
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 16,
                    vertical: 10,
                  ),
                  decoration: BoxDecoration(
                    color: widget.failed
                        ? t.colors.faultSoft
                        : t.colors.bubbleMine,
                    borderRadius: BorderRadius.circular(t.radii.bubble),
                    border: widget.failed
                        ? Border.all(color: t.colors.fault)
                        : null,
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    spacing: t.space.p6,
                    children: [
                      if (widget.text.isNotEmpty)
                        Text(
                          widget.text,
                          style: t.type.body.copyWith(
                            color: widget.failed
                                ? t.colors.ink
                                : t.colors.onBubbleMine,
                          ),
                        ),
                      if (widget.attachments.isNotEmpty)
                        Wrap(
                          spacing: t.space.p6,
                          runSpacing: t.space.p4,
                          children: [
                            for (final att in widget.attachments)
                              Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 8,
                                  vertical: 3,
                                ),
                                decoration: BoxDecoration(
                                  color: t.colors.surface,
                                  borderRadius: BorderRadius.circular(
                                    t.radii.button,
                                  ),
                                  border: Border.all(color: t.colors.border),
                                ),
                                child: Text(
                                  att,
                                  style: t.type.caption.copyWith(
                                    color: t.colors.inkMuted,
                                  ),
                                ),
                              ),
                          ],
                        ),
                      if (widget.edited)
                        Text(
                          '(edited)',
                          style: t.type.caption.copyWith(
                            color: widget.failed
                                ? t.colors.inkMuted
                                : t.colors.onBubbleMine.withValues(alpha: 0.72),
                          ),
                        ),
                    ],
                  ),
                ),
              if (widget.sending)
                Text(
                  'Sending…',
                  style: t.type.caption.copyWith(color: t.colors.inkMuted),
                ),
              if (widget.failed)
                IcLiveStatus(
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    spacing: t.space.p6,
                    children: [
                      IcIcon(name: 'warning', size: 13, color: t.colors.fault),
                      Flexible(
                        child: Text(
                          widget.errorText ?? 'Failed to send',
                          style: t.type.caption.copyWith(color: t.colors.fault),
                        ),
                      ),
                    ],
                  ),
                ),
              if (widget.actions.isNotEmpty)
                Wrap(
                  spacing: t.space.p6,
                  runSpacing: t.space.p4,
                  alignment: WrapAlignment.end,
                  children: widget.actions,
                ),
              if (hasHoverActions)
                Focus(
                  onFocusChange: (f) => setState(() => _actionsFocused = f),
                  child: AnimatedOpacity(
                    duration: const Duration(milliseconds: 120),
                    opacity: showActions ? 1.0 : 0.0,
                    child: _confirmingDelete
                        ? _buildDeleteConfirmBar(t)
                        : _buildUserActionBar(t),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildInlineEditor(IcThemeData t) {
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.accent),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          IcEditableText(
            controller: _editController!,
            focusNode: _editFocusNode!,
            maxLines: 8,
            minLines: 1,
            style: t.type.body,
            cursorColor: t.colors.accent,
            backgroundCursorColor: t.colors.border,
            selectionColor: t.colors.accentSoft,
            onChanged: (_) {
              if (_editError != null) setState(() => _editError = null);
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
                tone: IcButtonTone.ghost,
                size: IcControlSize.sm,
                onPressed: widget.onCancelEdit,
              ),
              IcButton(
                label: widget.editSaveLabel ?? 'Save',
                tone: IcButtonTone.primary,
                size: IcControlSize.sm,
                onPressed: _submitEdit,
              ),
            ],
          ),
        ],
      ),
    );
  }

  Widget _buildUserActionBar(IcThemeData t) {
    return Row(
      mainAxisSize: MainAxisSize.min,
      spacing: t.space.p10,
      children: [
        if (widget.copyText != null && widget.copyText!.isNotEmpty)
          _buildCopyButton(t),
        if (widget.onEdit != null)
          _buildActionLink(
            t: t,
            icon: 'pencil',
            label: 'Edit',
            semanticLabel: 'Edit message',
            onPressed: widget.onEdit!,
          ),
        if (widget.onDelete != null)
          _buildActionLink(
            t: t,
            icon: 'trash-2',
            label: 'Delete',
            semanticLabel: 'Delete message',
            onPressed: () => setState(() => _confirmingDelete = true),
          ),
      ],
    );
  }

  Widget _buildDeleteConfirmBar(IcThemeData t) {
    return Row(
      mainAxisSize: MainAxisSize.min,
      spacing: t.space.p8,
      children: [
        Text(
          'Delete message?',
          style: t.type.caption.copyWith(color: t.colors.fault),
        ),
        IcButton(
          label: 'Cancel',
          tone: IcButtonTone.ghost,
          size: IcControlSize.sm,
          onPressed: () => setState(() => _confirmingDelete = false),
        ),
        IcButton(
          label: 'Delete',
          tone: IcButtonTone.danger,
          size: IcControlSize.sm,
          onPressed: () {
            setState(() => _confirmingDelete = false);
            widget.onDelete?.call();
          },
        ),
      ],
    );
  }

  Widget _buildCopyButton(IcThemeData t) {
    final isErrorCopy = widget.failed && widget.role.toLowerCase() != 'user';
    return NakedButton(
      onPressed: _copy,
      semanticLabel: isErrorCopy ? 'Copy error details' : 'Copy message',
      builder: (_, state, _) => Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 4,
        children: [
          IcIcon(
            name: _copied ? 'check' : 'copy',
            size: 13,
            color: _copied
                ? t.colors.done
                : state.isHovered
                ? t.colors.ink
                : t.colors.inkMuted,
          ),
          Text(
            _copied ? 'Copied' : (isErrorCopy ? 'Copy details' : 'Copy'),
            style: t.type.caption.copyWith(
              color: _copied
                  ? t.colors.done
                  : state.isHovered
                  ? t.colors.ink
                  : t.colors.inkMuted,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildActionLink({
    required IcThemeData t,
    required String icon,
    required String label,
    required String semanticLabel,
    required VoidCallback onPressed,
  }) {
    return NakedButton(
      onPressed: onPressed,
      semanticLabel: semanticLabel,
      builder: (_, state, _) => Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 4,
        children: [
          IcIcon(
            name: icon,
            size: 13,
            color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
          ),
          Text(
            label,
            style: t.type.caption.copyWith(
              color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
            ),
          ),
        ],
      ),
    );
  }
}
