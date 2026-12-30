import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_provider_model_picker.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

enum IcChatComposerMode { idle, focused, streaming }

/// Centered 760px single-row pill composer matching IntoChat.figcraft Page 10 (v8.3 / v1.8).
final class IcChatComposer extends StatefulWidget {
  const IcChatComposer({
    super.key,
    this.value,
    this.placeholder = 'Ask anything…',
    this.mode = IcChatComposerMode.idle,
    this.modelLabel,
    this.brandAsset,
    this.attachments = const [],
    this.voiceStatus,
    this.voiceError,
    this.voiceActive = false,
    this.onSubmit,
    this.onStop,
    this.onAttach,
    this.onRemoveAttachment,
    this.onSelectModel,
    this.onVoice,
    this.onDismissVoiceError,
    this.popoverContent,
    this.popoverOpen = false,
    this.onDismissPopover,
    this.onEditLast,
    this.maxWidth = 760,
    this.draftRevision = 0,
  });

  final String? value;
  final String placeholder;
  final IcChatComposerMode mode;
  final String? modelLabel;
  final String? brandAsset;
  final List<String> attachments;
  final String? voiceStatus;
  final String? voiceError;
  final bool voiceActive;
  final ValueChanged<String>? onSubmit;
  final VoidCallback? onStop;
  final VoidCallback? onAttach;
  final ValueChanged<String>? onRemoveAttachment;
  final VoidCallback? onSelectModel;
  final VoidCallback? onVoice;
  final VoidCallback? onDismissVoiceError;
  final Widget? popoverContent;
  final bool popoverOpen;
  final VoidCallback? onDismissPopover;
  final VoidCallback? onEditLast;
  final double? maxWidth;
  final int draftRevision;

  @override
  State<IcChatComposer> createState() => _IcChatComposerState();
}

final class _IcChatComposerState extends State<IcChatComposer> {
  late final TextEditingController _controller = TextEditingController(
    text: widget.value ?? '',
  );
  late final FocusNode _focus = FocusNode(onKeyEvent: _handleKeyEvent);
  final LayerLink _link = LayerLink();
  final OverlayPortalController _portal = OverlayPortalController();
  bool _focused = false;

  KeyEventResult _handleKeyEvent(FocusNode node, KeyEvent event) {
    if (event is KeyDownEvent &&
        event.logicalKey == LogicalKeyboardKey.arrowUp &&
        _controller.text.isEmpty &&
        !widget.popoverOpen &&
        widget.mode != IcChatComposerMode.streaming &&
        widget.onEditLast != null) {
      widget.onEditLast!();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  @override
  void initState() {
    super.initState();
    _focus.addListener(() {
      if (mounted) setState(() => _focused = _focus.hasFocus);
    });
    _syncPortal();
  }

  @override
  void didUpdateWidget(IcChatComposer old) {
    super.didUpdateWidget(old);
    final draftRestored = widget.draftRevision != old.draftRevision;
    if (draftRestored && widget.value != null && widget.value!.isNotEmpty) {
      final restored = widget.value!;
      final existing = _controller.text;
      if (existing.trim().isEmpty) {
        _controller.value = TextEditingValue(
          text: restored,
          selection: TextSelection.collapsed(offset: restored.length),
        );
      } else if (!existing.contains(restored)) {
        final merged = '${existing.trimRight()}\n$restored';
        _controller.value = TextEditingValue(
          text: merged,
          selection: TextSelection.collapsed(offset: merged.length),
        );
      }
      _focus.requestFocus();
    } else if (widget.value != null &&
        widget.value != old.value &&
        !_focused &&
        _controller.text != widget.value) {
      _controller.text = widget.value!;
    }
    if (old.popoverOpen != widget.popoverOpen ||
        old.popoverContent != widget.popoverContent) {
      _syncPortal();
    }
  }

  void _syncPortal() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      final shouldShow = widget.popoverOpen && widget.popoverContent != null;
      if (shouldShow) {
        if (!_portal.isShowing) _portal.show();
      } else {
        if (_portal.isShowing) _portal.hide();
      }
    });
  }

  @override
  void dispose() {
    _controller.dispose();
    _focus.dispose();
    super.dispose();
  }

  static String _attachmentLabel(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) return trimmed;
    final parts = trimmed.split(RegExp(r'[/\\]'));
    for (var i = parts.length - 1; i >= 0; i--) {
      if (parts[i].isNotEmpty) return parts[i];
    }
    return trimmed;
  }

  void _submit() {
    final text = _controller.text.trim();
    if ((text.isEmpty && widget.attachments.isEmpty) ||
        widget.onSubmit == null) {
      return;
    }
    widget.onSubmit!(text);
    _controller.clear();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isStreaming = widget.mode == IcChatComposerMode.streaming;
    final isFocused =
        !isStreaming && (_focused || widget.mode == IcChatComposerMode.focused);
    final pill = GestureDetector(
      onTap: _focus.requestFocus,
      child: AnimatedContainer(
        duration: t.motion.micro,
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: isFocused ? t.colors.surface : t.colors.recessed,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(
            color: isFocused ? t.colors.accent : t.colors.border,
            width: isFocused ? 1.5 : 1.0,
          ),
          boxShadow: isFocused ? t.focusRing : const [],
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p6,
          children: [
            if (widget.attachments.isNotEmpty)
              Wrap(
                spacing: t.space.p6,
                runSpacing: t.space.p6,
                children: [
                  for (final att in widget.attachments)
                    Builder(
                      builder: (_) {
                        final label = _attachmentLabel(att);
                        return Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 3,
                          ),
                          decoration: BoxDecoration(
                            color: t.colors.surface,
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
                              Text(label, style: t.type.caption),
                              if (widget.onRemoveAttachment != null)
                                NakedButton(
                                  onPressed: () =>
                                      widget.onRemoveAttachment!(att),
                                  semanticLabel: 'Remove $label',
                                  tooltip: 'Remove $label',
                                  builder: (_, state, _) => Padding(
                                    padding: const EdgeInsets.only(left: 2),
                                    child: IcIcon(
                                      name: 'x',
                                      size: 12,
                                      color: state.isHovered
                                          ? t.colors.ink
                                          : t.colors.inkMuted,
                                    ),
                                  ),
                                ),
                            ],
                          ),
                        );
                      },
                    ),
                ],
              ),
            if (widget.voiceError != null && widget.voiceError!.isNotEmpty)
              Builder(
                builder: (_) {
                  final (bg, fg, _) = t.colors.toneColors(IcStatusTone.fault);
                  return Container(
                    padding: EdgeInsets.symmetric(
                      horizontal: t.space.p10,
                      vertical: t.space.p6,
                    ),
                    decoration: BoxDecoration(
                      color: bg,
                      borderRadius: BorderRadius.circular(t.radii.sm),
                      border: Border.all(color: fg.withValues(alpha: 0.4)),
                    ),
                    child: Row(
                      spacing: t.space.p8,
                      children: [
                        IcIcon(name: 'circle-alert', size: 14, color: fg),
                        Expanded(
                          child: Text(
                            widget.voiceError!,
                            style: t.type.caption.copyWith(color: t.colors.ink),
                          ),
                        ),
                        if (widget.onDismissVoiceError != null)
                          IcButton(
                            label: 'Dismiss',
                            tone: IcButtonTone.ghost,
                            size: IcControlSize.sm,
                            onPressed: widget.onDismissVoiceError,
                          ),
                      ],
                    ),
                  );
                },
              ),
            if (widget.voiceStatus != null && widget.voiceStatus!.isNotEmpty)
              widget.voiceActive
                  ? Row(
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
                          style: t.type.captionStrong.copyWith(
                            color: t.colors.accent,
                          ),
                        ),
                      ],
                    )
                  : Text(
                      widget.voiceStatus!,
                      style: t.type.caption.copyWith(color: t.colors.inkMuted),
                    ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.center,
              spacing: t.space.p8,
              children: [
                if (widget.modelLabel != null && widget.modelLabel!.isNotEmpty)
                  NakedButton(
                    onPressed: widget.onSelectModel,
                    semanticLabel: 'Select AI model',
                    builder: (_, state, _) => Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 5,
                      ),
                      decoration: BoxDecoration(
                        color: state.isHovered
                            ? t.colors.overlayHover
                            : const Color(0x00000000),
                        borderRadius: BorderRadius.circular(t.radii.sm),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        spacing: 6,
                        children: [
                          IcBrandIcon(
                            assetId:
                                widget.brandAsset ??
                                'assets/icons/svg/intochat.svg',
                            size: 22,
                          ),
                          Text(
                            widget.modelLabel!,
                            style: t.type.controlLabel.copyWith(
                              color: t.colors.ink,
                            ),
                          ),
                          IcIcon(
                            name: 'chevron-down',
                            size: 12,
                            color: t.colors.inkMuted,
                          ),
                        ],
                      ),
                    ),
                  ),
                if (widget.onAttach != null)
                  IcIconButton(
                    icon: 'plus',
                    tooltip: 'Attach file or import meeting history (.ics, calendar.sqlite, plaud.sqlite)',
                    size: 28,
                    onPressed: widget.onAttach,
                  ),
                Expanded(
                  child: Stack(
                    alignment: Alignment.centerLeft,
                    children: [
                      ValueListenableBuilder<TextEditingValue>(
                        valueListenable: _controller,
                        builder: (_, val, _) => val.text.isEmpty
                            ? IgnorePointer(
                                child: Text(
                                  widget.placeholder,
                                  maxLines: 1,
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
                ),
                if (widget.onVoice != null)
                  IcIconButton(
                    icon: 'mic',
                    tooltip: widget.voiceActive
                        ? 'Stop dictation'
                        : 'Dictate prompt',
                    tone: widget.voiceActive
                        ? IcButtonTone.danger
                        : IcButtonTone.ghost,
                    size: 28,
                    onPressed: widget.onVoice,
                  ),
                if (isStreaming)
                  IcButton(
                    label: 'Stop',
                    icon: 'square',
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

    Widget buildPopoverCard() {
      if (widget.popoverContent is IcProviderModelPicker) {
        return ConstrainedBox(
          constraints: BoxConstraints(maxWidth: widget.maxWidth ?? 760),
          child: DecoratedBox(
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(t.radii.card),
              boxShadow: t.elevation.md,
            ),
            child: widget.popoverContent!,
          ),
        );
      }

      return ConstrainedBox(
        constraints: BoxConstraints(maxWidth: widget.maxWidth ?? 760),
        child: Container(
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
            boxShadow: t.elevation.md,
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (widget.onDismissPopover != null)
                Align(
                  alignment: Alignment.centerRight,
                  child: Padding(
                    padding: EdgeInsets.fromLTRB(
                      t.space.p8,
                      t.space.p6,
                      t.space.p8,
                      0,
                    ),
                    child: IcIconButton(
                      icon: 'x',
                      tooltip: 'Dismiss',
                      size: 22,
                      onPressed: widget.onDismissPopover,
                    ),
                  ),
                ),
              widget.popoverContent!,
            ],
          ),
        ),
      );
    }

    final hasOverlay = Overlay.maybeOf(context) != null;
    final Widget inner = hasOverlay
        ? CompositedTransformTarget(
            link: _link,
            child: OverlayPortal(
              controller: _portal,
              overlayChildBuilder: (_) => IcTheme(
                data: t,
                child: CallbackShortcuts(
                  bindings: {
                    const SingleActivator(LogicalKeyboardKey.escape): () {
                      widget.onDismissPopover?.call();
                    },
                  },
                  child: Focus(
                    autofocus: true,
                    child: Stack(
                      children: [
                        Positioned.fill(
                          child: GestureDetector(
                            behavior: HitTestBehavior.translucent,
                            onTap: widget.onDismissPopover,
                          ),
                        ),
                        CompositedTransformFollower(
                          link: _link,
                          showWhenUnlinked: false,
                          targetAnchor: Alignment.topLeft,
                          followerAnchor: Alignment.bottomLeft,
                          offset: Offset(0, -t.space.p8),
                          child: UnconstrainedBox(
                            alignment: Alignment.bottomLeft,
                            child: buildPopoverCard(),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
              child: pill,
            ),
          )
        : CallbackShortcuts(
            bindings: {
              const SingleActivator(LogicalKeyboardKey.escape): () {
                if (widget.popoverOpen) widget.onDismissPopover?.call();
              },
            },
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p8,
              children: [
                if (widget.popoverOpen && widget.popoverContent != null)
                  Align(
                    alignment: Alignment.centerLeft,
                    child: buildPopoverCard(),
                  ),
                pill,
              ],
            ),
          );

    return Padding(
      padding: EdgeInsets.fromLTRB(
        t.space.p20,
        t.space.p8,
        t.space.p20,
        t.space.p16,
      ),
      child: Center(
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: widget.maxWidth ?? 760),
          child: inner,
        ),
      ),
    );
  }
}
