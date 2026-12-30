import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

enum IcTextBoxKind { text, search, number, secret, multiline }

final class IcTextBox extends StatefulWidget {
  static const Duration defaultLiveChangeDebounce = Duration(milliseconds: 200);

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
    this.debounceDuration,
    this.flushChangedOnSubmit = true,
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
  final Duration? debounceDuration;
  final bool flushChangedOnSubmit;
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
  Timer? _debounceTimer;
  String? _pendingChange;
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
    if (widget.autofocus && widget.enabled) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted &&
            widget.autofocus &&
            widget.enabled &&
            !_focusNode.hasFocus) {
          _focusNode.requestFocus();
        }
      });
    }
  }

  @override
  void didUpdateWidget(IcTextBox old) {
    super.didUpdateWidget(old);
    if (widget.autofocus && !old.autofocus && widget.enabled) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted &&
            widget.autofocus &&
            widget.enabled &&
            !_focusNode.hasFocus) {
          _focusNode.requestFocus();
        }
      });
    }
    if (widget.debounceDuration == null ||
        widget.debounceDuration! <= Duration.zero) {
      _flushPendingChange();
    }
    if (widget.controller == null &&
        widget.value != null &&
        widget.value != old.value &&
        !_focused &&
        _controller.text != widget.value) {
      _controller.text = widget.value!;
    }
  }

  void _handleChanged(String value) {
    final onChanged = widget.onChanged;
    if (onChanged == null) return;
    final debounce = widget.debounceDuration;
    if (debounce == null || debounce <= Duration.zero) {
      onChanged(value);
      return;
    }
    _pendingChange = value;
    _debounceTimer?.cancel();
    _debounceTimer = Timer(debounce, _flushPendingChange);
  }

  void _handleSubmitted(String value) {
    if (widget.flushChangedOnSubmit) {
      _flushPendingChange();
    } else {
      _cancelPendingChange();
    }
    widget.onSubmitted?.call(value);
  }

  void _flushPendingChange() {
    _debounceTimer?.cancel();
    _debounceTimer = null;
    final pending = _pendingChange;
    _pendingChange = null;
    if (pending != null) {
      widget.onChanged?.call(pending);
    }
  }

  void _cancelPendingChange() {
    _debounceTimer?.cancel();
    _debounceTimer = null;
    _pendingChange = null;
  }

  void _onFocusChanged() {
    final hasFocus = _focusNode.hasFocus;
    if (_focused && !hasFocus) {
      _flushPendingChange();
    }
    if (mounted) setState(() => _focused = hasFocus);
  }

  @override
  void dispose() {
    _flushPendingChange();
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
    final isSearch = widget.kind == IcTextBoxKind.search;
    final hasError = widget.error != null && widget.error!.isNotEmpty;
    final fillColor = !widget.enabled
        ? t.colors.recessed
        : (isSearch && !_focused)
        ? t.colors.recessed
        : t.colors.surface;
    final borderColor = hasError
        ? t.colors.fault
        : _focused
        ? t.colors.accent
        : isSearch
        ? t.colors.border
        : t.colors.borderStrong;
    final borderWidth = _focused
        ? 1.5
        : hasError
        ? 1.5
        : 1.0;

    final editorRow = Row(
      crossAxisAlignment: isMultiline
          ? CrossAxisAlignment.start
          : CrossAxisAlignment.center,
      spacing: t.space.p8,
      children: [
        if (isSearch)
          IcIcon(name: 'search', size: 14, color: t.colors.inkMuted),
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
              IcEditableText(
                controller: _controller,
                focusNode: _focusNode,
                autofocus: widget.autofocus,
                readOnly: !widget.enabled,
                enabled: widget.enabled,
                obscureText: isSecret && !_revealed,
                maxLines: isMultiline ? (widget.maxLines ?? 5) : 1,
                minLines: 1,
                inputFormatters: widget.maxLength != null
                    ? [LengthLimitingTextInputFormatter(widget.maxLength)]
                    : null,
                keyboardType: switch (widget.kind) {
                  IcTextBoxKind.number => TextInputType.number,
                  IcTextBoxKind.multiline => TextInputType.multiline,
                  _ => TextInputType.text,
                },
                style: isSecret ? t.type.codeInline : t.type.body,
                cursorColor: t.colors.accent,
                backgroundCursorColor: t.colors.border,
                selectionColor: t.colors.accentSoft,
                onChanged: widget.onChanged != null ? _handleChanged : null,
                onSubmitted:
                    (widget.onSubmitted != null ||
                        (widget.onChanged != null &&
                            widget.debounceDuration != null &&
                            widget.debounceDuration! > Duration.zero))
                    ? _handleSubmitted
                    : null,
                textInputAction: isMultiline
                    ? TextInputAction.newline
                    : TextInputAction.done,
              ),
            ],
          ),
        ),
        if (widget.sealed)
          Text('SEALED', style: t.type.keyCap.copyWith(color: t.colors.done)),
        if (isSecret && widget.revealable)
          NakedButton(
            onPressed: () => setState(() => _revealed = !_revealed),
            builder: (_, state, _) => IcIcon(
              name: _revealed ? 'eye-slash' : 'eye',
              size: 14,
              color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
            ),
          ),
        if (widget.shortcutHint != null && widget.shortcutHint!.isNotEmpty)
          Text(
            widget.shortcutHint!,
            style: t.type.keyCap.copyWith(color: t.colors.inkMuted),
          ),
      ],
    );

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
          AnimatedContainer(
            duration: t.motion.micro,
            constraints: isMultiline
                ? const BoxConstraints(minHeight: 52)
                : const BoxConstraints(minHeight: 32),
            padding: EdgeInsets.symmetric(
              horizontal: t.space.p12,
              vertical: isMultiline ? t.space.p8 : t.space.p6,
            ),
            decoration: BoxDecoration(
              color: fillColor,
              borderRadius: BorderRadius.circular(t.radii.input),
              border: Border.all(color: borderColor, width: borderWidth),
              boxShadow: _focused
                  ? [
                      BoxShadow(
                        color: t.colors.accent.withValues(alpha: 0.20),
                        blurRadius: 0,
                        spreadRadius: 2.0,
                      ),
                    ]
                  : const [],
            ),
            child: isMultiline
                ? Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    spacing: t.space.p4,
                    children: [
                      editorRow,
                      if (widget.maxLength != null)
                        Align(
                          alignment: Alignment.centerRight,
                          child: ValueListenableBuilder<TextEditingValue>(
                            valueListenable: _controller,
                            builder: (_, val, _) => Text(
                              '${val.text.length} / ${widget.maxLength} chars',
                              style: t.type.keyCap.copyWith(
                                fontWeight: FontWeight.w400,
                                color: t.colors.inkMuted,
                              ),
                            ),
                          ),
                        ),
                    ],
                  )
                : editorRow,
          ),
          if (hasError || (widget.helper != null && widget.helper!.isNotEmpty))
            hasError
                ? IcLiveStatus(
                    child: Text(
                      widget.error!,
                      style: t.type.caption.copyWith(color: t.colors.fault),
                    ),
                  )
                : Text(widget.helper!, style: t.type.caption),
        ],
      ),
    );
  }
}
