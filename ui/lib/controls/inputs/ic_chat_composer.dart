import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';

enum IcChatComposerMode { idle, focused, streaming }

final class IcChatComposer extends StatefulWidget {
  const IcChatComposer({
    super.key,
    this.value,
    this.placeholder = 'Ask anything...',
    this.mode = IcChatComposerMode.idle,
    this.modelLabel,
    this.attachments = const [],
    this.voiceStatus,
    this.onSubmit,
    this.onStop,
    this.onAttach,
    this.onSelectModel,
  });

  final String? value;
  final String placeholder;
  final IcChatComposerMode mode;
  final String? modelLabel;
  final List<String> attachments;
  final String? voiceStatus;
  final ValueChanged<String>? onSubmit;
  final VoidCallback? onStop;
  final VoidCallback? onAttach;
  final VoidCallback? onSelectModel;

  @override
  State<IcChatComposer> createState() => _IcChatComposerState();
}

final class _IcChatComposerState extends State<IcChatComposer> {
  late final TextEditingController _controller = TextEditingController(
    text: widget.value ?? '',
  );
  final FocusNode _focus = FocusNode();
  bool _focused = false;

  @override
  void initState() {
    super.initState();
    _focus.addListener(() {
      if (mounted) setState(() => _focused = _focus.hasFocus);
    });
  }

  @override
  void didUpdateWidget(IcChatComposer old) {
    super.didUpdateWidget(old);
    if (widget.value != null &&
        widget.value != old.value &&
        !_focused &&
        _controller.text != widget.value) {
      _controller.text = widget.value!;
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _submit() {
    final text = _controller.text.trim();
    if (text.isEmpty || widget.onSubmit == null) return;
    widget.onSubmit!(text);
    _controller.clear();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isStreaming = widget.mode == IcChatComposerMode.streaming;
    final isFocused =
        !isStreaming && (_focused || widget.mode == IcChatComposerMode.focused);

    return GestureDetector(
      onTap: _focus.requestFocus,
      child: AnimatedContainer(
        duration: t.motion.micro,
        padding: EdgeInsets.fromLTRB(
          t.space.p14,
          t.space.p10,
          t.space.p12,
          t.space.p10,
        ),
        decoration: BoxDecoration(
          color: isFocused ? t.colors.surface : t.colors.recessed,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(
            color: isFocused ? t.colors.accent : t.colors.border,
            width: isFocused ? 2.0 : 1.0,
          ),
          boxShadow: isFocused ? t.focusRing : const [],
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p8,
          children: [
            if (widget.attachments.isNotEmpty)
              Wrap(
                spacing: t.space.p6,
                runSpacing: t.space.p6,
                children: [
                  for (final att in widget.attachments)
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3,
                      ),
                      decoration: BoxDecoration(
                        color: t.colors.recessed,
                        borderRadius: BorderRadius.circular(t.radii.sm),
                        border: Border.all(color: t.colors.border),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        spacing: 4,
                        children: [
                          IcIcon(
                            name: 'paperclip',
                            size: 12,
                            color: t.colors.inkMuted,
                          ),
                          Text(att, style: t.type.caption),
                        ],
                      ),
                    ),
                ],
              ),
            if (widget.voiceStatus != null && widget.voiceStatus!.isNotEmpty)
              Row(
                spacing: t.space.p6,
                children: [
                  Container(
                    width: 8,
                    height: 8,
                    decoration: BoxDecoration(
                      color: t.colors.accent,
                      shape: BoxShape.circle,
                    ),
                  ),
                  Text(
                    widget.voiceStatus!,
                    style: t.type.codeInline.copyWith(
                      fontWeight: FontWeight.w600,
                      color: t.colors.accent,
                    ),
                  ),
                ],
              ),
            Stack(
              alignment: Alignment.topLeft,
              children: [
                ValueListenableBuilder<TextEditingValue>(
                  valueListenable: _controller,
                  builder: (_, val, _) => val.text.isEmpty
                      ? IgnorePointer(
                          child: Text(
                            widget.placeholder,
                            style: t.type.body.copyWith(
                              color: t.colors.inkSubtle,
                            ),
                          ),
                        )
                      : const SizedBox.shrink(),
                ),
                EditableText(
                  controller: _controller,
                  focusNode: _focus,
                  maxLines: 5,
                  minLines: 1,
                  style: t.type.body,
                  cursorColor: t.colors.accent,
                  backgroundCursorColor: t.colors.border,
                  selectionColor: t.colors.accentSoft,
                  onSubmitted: (_) => _submit(),
                ),
              ],
            ),
            Row(
              spacing: t.space.p6,
              children: [
                if (widget.onAttach != null)
                  IcIconButton(
                    icon: 'paperclip',
                    tooltip: 'Attach file',
                    size: 28,
                    onPressed: widget.onAttach,
                  ),
                if (widget.modelLabel != null && widget.modelLabel!.isNotEmpty)
                  NakedButton(
                    onPressed: widget.onSelectModel,
                    builder: (_, state, _) => Container(
                      padding: EdgeInsets.symmetric(
                        horizontal: t.space.p8,
                        vertical: t.space.p4,
                      ),
                      decoration: BoxDecoration(
                        color: state.isHovered
                            ? t.colors.overlayHover
                            : const Color(0x00000000),
                        borderRadius: BorderRadius.circular(t.radii.sm),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        spacing: 4,
                        children: [
                          Text(
                            widget.modelLabel!,
                            style: t.type.keyCap.copyWith(color: t.colors.ink),
                          ),
                          IcIcon(
                            name: 'caret-down',
                            size: 11,
                            color: t.colors.inkMuted,
                          ),
                        ],
                      ),
                    ),
                  ),
                const Spacer(),
                if (isStreaming)
                  IcButton(
                    label: 'Stop',
                    icon: 'stop',
                    tone: IcButtonTone.dangerPrimary,
                    size: IcControlSize.sm,
                    onPressed: widget.onStop,
                  )
                else
                  IcButton(
                    label: 'Send',
                    icon: 'arrow-up',
                    tone: IcButtonTone.primary,
                    size: IcControlSize.sm,
                    onPressed: widget.onSubmit != null ? _submit : null,
                  ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
