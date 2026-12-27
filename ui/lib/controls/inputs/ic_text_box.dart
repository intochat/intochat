import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

enum IcTextBoxKind { text, search, number, secret, multiline }

final class IcTextBox extends StatefulWidget {
  const IcTextBox({
    super.key,
    this.label,
    this.value,
    this.placeholder,
    this.helper,
    this.error,
    this.kind = IcTextBoxKind.text,
    this.enabled = true,
    this.autofocus = false,
    this.controller,
    this.focusNode,
    this.onChanged,
    this.onSubmitted,
    this.semanticsId,
    this.maxLines,
    this.shortcutHint,
    this.sealed = false,
    this.revealable = true,
    this.maxLength,
  });

  final String? label;
  final String? value;
  final String? placeholder;
  final String? helper;
  final String? error;
  final IcTextBoxKind kind;
  final bool enabled;
  final bool autofocus;
  final TextEditingController? controller;
  final FocusNode? focusNode;
  final ValueChanged<String>? onChanged;
  final ValueChanged<String>? onSubmitted;
  final String? semanticsId;
  final int? maxLines;
  final String? shortcutHint;
  final bool sealed;
  final bool revealable;
  final int? maxLength;

  @override
  State<IcTextBox> createState() => _IcTextBoxState();
}

final class _IcTextBoxState extends State<IcTextBox> {
  TextEditingController? _ownedController;
  FocusNode? _ownedFocusNode;
  bool _focused = false;
  bool _revealed = false;

  TextEditingController get _controller =>
      widget.controller ??
      (_ownedController ??= TextEditingController(text: widget.value ?? ''));

  FocusNode get _focusNode =>
      widget.focusNode ?? (_ownedFocusNode ??= FocusNode());

  @override
  void initState() {
    super.initState();
    _focusNode.addListener(_onFocusChanged);
  }

  @override
  void didUpdateWidget(IcTextBox old) {
    super.didUpdateWidget(old);
    if (widget.controller == null &&
        widget.value != null &&
        widget.value != old.value &&
        !_focused &&
        _controller.text != widget.value) {
      _controller.text = widget.value!;
    }
  }

  void _onFocusChanged() {
    if (mounted) setState(() => _focused = _focusNode.hasFocus);
  }

  @override
  void dispose() {
    _focusNode.removeListener(_onFocusChanged);
    _ownedController?.dispose();
    _ownedFocusNode?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isMultiline = widget.kind == IcTextBoxKind.multiline;
    final isSecret = widget.kind == IcTextBoxKind.secret;
    final borderColor = widget.error != null && widget.error!.isNotEmpty
        ? t.colors.fault
        : _focused
        ? t.colors.accent
        : t.colors.border;

    return Semantics(
      identifier: widget.semanticsId,
      textField: true,
      enabled: widget.enabled,
      label: widget.label ?? widget.placeholder ?? 'Text input',
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          if (widget.label != null && widget.label!.isNotEmpty)
            Text(
              widget.label!,
              style: t.type.caption.copyWith(color: t.colors.ink),
            ),
          GestureDetector(
            onTap: widget.enabled ? _focusNode.requestFocus : null,
            child: AnimatedContainer(
              duration: t.motion.micro,
              constraints: isMultiline
                  ? null
                  : const BoxConstraints(minHeight: 32),
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p12,
                vertical: isMultiline ? t.space.p10 : t.space.p6,
              ),
              decoration: BoxDecoration(
                color: widget.enabled ? t.colors.surface : t.colors.recessed,
                borderRadius: BorderRadius.circular(t.radii.input),
                border: Border.all(
                  color: borderColor,
                  width: _focused ? 1.5 : 1,
                ),
                boxShadow: _focused ? t.focusRing : const [],
              ),
              child: Row(
                crossAxisAlignment: isMultiline
                    ? CrossAxisAlignment.start
                    : CrossAxisAlignment.center,
                spacing: t.space.p8,
                children: [
                  if (widget.kind == IcTextBoxKind.search)
                    IcIcon(name: 'search', size: 15, color: t.colors.inkMuted),
                  Expanded(
                    child: Stack(
                      alignment: Alignment.centerLeft,
                      children: [
                        ValueListenableBuilder<TextEditingValue>(
                          valueListenable: _controller,
                          builder: (_, val, _) =>
                              val.text.isEmpty &&
                                  widget.placeholder != null &&
                                  widget.placeholder!.isNotEmpty
                              ? IgnorePointer(
                                  child: Text(
                                    widget.placeholder!,
                                    maxLines: isMultiline ? 2 : 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: t.type.body.copyWith(
                                      color: t.colors.inkSubtle,
                                    ),
                                  ),
                                )
                              : const SizedBox.shrink(),
                        ),
                        EditableText(
                          controller: _controller,
                          focusNode: _focusNode,
                          autofocus: widget.autofocus,
                          readOnly: !widget.enabled,
                          obscureText: isSecret && !_revealed,
                          maxLines: isMultiline ? (widget.maxLines ?? 5) : 1,
                          minLines: 1,
                          inputFormatters: widget.maxLength != null
                              ? [
                                  LengthLimitingTextInputFormatter(
                                    widget.maxLength,
                                  ),
                                ]
                              : null,
                          keyboardType: switch (widget.kind) {
                            IcTextBoxKind.number => TextInputType.number,
                            IcTextBoxKind.multiline => TextInputType.multiline,
                            _ => TextInputType.text,
                          },
                          style: isSecret ? t.type.mono : t.type.body,
                          cursorColor: t.colors.accent,
                          backgroundCursorColor: t.colors.border,
                          selectionColor: t.colors.accentSoft,
                          onChanged: widget.onChanged,
                          onSubmitted: widget.onSubmitted,
                          textInputAction: isMultiline
                              ? TextInputAction.newline
                              : TextInputAction.done,
                        ),
                      ],
                    ),
                  ),
                  if (widget.sealed)
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 6,
                        vertical: 2,
                      ),
                      decoration: BoxDecoration(
                        color: t.colors.doneSoft,
                        borderRadius: BorderRadius.circular(t.radii.sm),
                      ),
                      child: Text(
                        'SEALED',
                        style: t.type.keyCap.copyWith(color: t.colors.done),
                      ),
                    ),
                  if (isSecret && widget.revealable)
                    GestureDetector(
                      onTap: () => setState(() => _revealed = !_revealed),
                      child: IcIcon(
                        name: _revealed ? 'eye-slash' : 'eye',
                        size: 15,
                        color: t.colors.inkMuted,
                      ),
                    ),
                  if (widget.shortcutHint != null &&
                      widget.shortcutHint!.isNotEmpty)
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 6,
                        vertical: 2,
                      ),
                      decoration: BoxDecoration(
                        color: t.colors.recessed,
                        borderRadius: BorderRadius.circular(t.radii.keyCap),
                        border: Border.all(color: t.colors.borderStrong),
                      ),
                      child: Text(widget.shortcutHint!, style: t.type.keyCap),
                    ),
                ],
              ),
            ),
          ),
          if ((widget.error != null && widget.error!.isNotEmpty) ||
              (widget.helper != null && widget.helper!.isNotEmpty) ||
              (isMultiline && widget.maxLength != null))
            Row(
              children: [
                Expanded(
                  child: widget.error != null && widget.error!.isNotEmpty
                      ? Text(
                          widget.error!,
                          style: t.type.caption.copyWith(color: t.colors.fault),
                        )
                      : widget.helper != null && widget.helper!.isNotEmpty
                      ? Text(widget.helper!, style: t.type.caption)
                      : const SizedBox.shrink(),
                ),
                if (isMultiline && widget.maxLength != null)
                  ValueListenableBuilder<TextEditingValue>(
                    valueListenable: _controller,
                    builder: (_, val, _) => Text(
                      '${val.text.length} / ${widget.maxLength} chars',
                      style: t.type.codeInline.copyWith(
                        color: t.colors.inkMuted,
                      ),
                    ),
                  ),
              ],
            ),
        ],
      ),
    );
  }
}
