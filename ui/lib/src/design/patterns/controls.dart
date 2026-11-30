// Ported from the design prototype (E:\intochat\design, packages/ui). Copied, not depended on.
import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/ui_colors.dart';
import '../../theme/ui_shadows.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';
import '../../primitives/display_primitives.dart';
import '../keys.dart';

class UiBtn extends StatefulWidget {
  const UiBtn({
    super.key,
    required this.label,
    required this.onTap,
    this.primary = false,
    this.danger = false,
    this.icon,
    this.small = false,
  });

  final String label;
  final VoidCallback? onTap;
  final bool primary;

  /// Destructive: red fill when primary, red text and edge when secondary.
  final bool danger;
  final IconData? icon;
  final bool small;

  @override
  State<UiBtn> createState() => _BtnState();
}

class _BtnState extends State<UiBtn> {
  bool _hover = false;
  bool _down = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final disabled = widget.onTap == null;
    final fill = widget.danger ? c.error : (_hover ? c.accentHover : c.accent);
    final bg = widget.primary
        ? fill
        : (_hover
              ? (widget.danger ? c.errorBg : c.surfaceSunk)
              : c.surfaceCard);
    final fg = widget.primary
        ? (widget.danger && c.isDark ? c.surfaceInk : c.onAccent)
        : (widget.danger ? c.error : c.textStrong);
    // Inside a keyboard group the button is a stop (SelectionRing when selected).
    return Stop(
      onActivate: widget.onTap,
      isDefault: widget.primary,
      builder: (context, v) => Opacity(
        opacity: disabled ? 0.45 : 1,
        child: MouseRegion(
          cursor: disabled ? MouseCursor.defer : SystemMouseCursors.click,
          onEnter: (_) => setState(() => _hover = true),
          onExit: (_) => setState(() => _hover = false),
          child: GestureDetector(
            onTapDown: (_) => setState(() => _down = true),
            onTapUp: (_) => setState(() => _down = false),
            onTapCancel: () => setState(() => _down = false),
            onTap: widget.onTap,
            child: SelectionRing(
              on: v.selected,
              child: AnimatedContainer(
                duration: UiMotionTokens.fast,
                transform: Matrix4.translationValues(0, _down ? 1 : 0, 0),
                height: widget.small ? 30 : 36,
                padding: EdgeInsets.symmetric(
                  horizontal: widget.small ? 10 : 14,
                ),
                decoration: BoxDecoration(
                  color: bg,
                  borderRadius: BorderRadius.circular(UiRadius.button),
                  border: widget.primary
                      ? null
                      : Border.all(
                          color: widget.danger ? c.error : c.borderInput,
                        ),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  // Centred when a parent stretches the button.
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    if (widget.icon != null) ...[
                      Icon(widget.icon, size: 15, color: fg),
                      const SizedBox(width: 6),
                    ],
                    Text(
                      widget.label,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w600,
                        color: fg,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// Plain text field on EditableText (no Material).
class UiPatternField extends StatelessWidget {
  const UiPatternField({
    super.key,
    required this.controller,
    required this.focusNode,
    this.placeholder = '',
    this.style,
    this.onSubmitted,
    this.maxLines = 1,
    this.minLines,
    this.obscure = false,
    this.onChanged,
  });

  final TextEditingController controller;
  final FocusNode focusNode;
  final String placeholder;
  final TextStyle? style;
  final ValueChanged<String>? onSubmitted;
  final int? maxLines;
  final int? minLines;
  final bool obscure;
  final ValueChanged<String>? onChanged;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final st = style ?? UiType.textStyle(14, color: c.textStrong);
    return ListenableBuilder(
      listenable: controller,
      builder: (context, _) => Stack(
        children: [
          if (controller.text.isEmpty)
            IgnorePointer(
              child: Text(
                placeholder,
                maxLines: 1,
                style: st.copyWith(color: c.textSubtle),
              ),
            ),
          EditableText(
            controller: controller,
            focusNode: focusNode,
            style: st,
            cursorColor: c.accent,
            backgroundCursorColor: c.textSubtle,
            selectionColor: c.accentTint,
            maxLines: maxLines,
            minLines: minLines,
            onSubmitted: onSubmitted,
            // Desktop behaviour: Return submits but the field keeps focus.
            onEditingComplete: maxLines == 1 ? () {} : null,
            onChanged: onChanged,
            obscureText: obscure,
            obscuringCharacter: '•',
            keyboardType: maxLines == 1
                ? TextInputType.text
                : TextInputType.multiline,
          ),
        ],
      ),
    );
  }
}

/// "Needs you": a raised hand when a session waits for your response.
class NeedsYouIcon extends StatelessWidget {
  const NeedsYouIcon({super.key, this.size = 14});

  final double size;

  @override
  Widget build(BuildContext context) =>
      Icon(LucideIcons.hand, size: size, color: UiColors.of(context).accent);
}

/// On/off switch. Saves at once; the caller shows the toast.

enum UiTagTone { neutral, accent, done, working, error }

/// Compact framed tag / status pill (DESIGN.md §11.8).
class UiTag extends StatelessWidget {
  const UiTag(
    this.label, {
    super.key,
    this.tone = UiTagTone.neutral,
    this.icon,
    this.trailing,
    this.selected = false,
    this.onTap,
  });

  final String label;
  final UiTagTone tone;
  final IconData? icon;
  final String? trailing;
  final bool selected;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (bg, fg, borderColor) = switch (tone) {
      UiTagTone.neutral => (c.surfaceSunk, c.textBody, c.borderHairline),
      UiTagTone.accent => (
        c.accentTint,
        c.accent,
        c.accent.withValues(alpha: 0.4),
      ),
      UiTagTone.done => (c.doneBg, c.done, c.done.withValues(alpha: 0.25)),
      UiTagTone.working => (
        c.workingBg,
        c.working,
        c.working.withValues(alpha: 0.25),
      ),
      UiTagTone.error => (c.errorBg, c.error, c.error.withValues(alpha: 0.25)),
    };
    final iconColor = tone == UiTagTone.neutral ? c.textMuted : fg;
    final chip = Container(
      height: 22,
      padding: const EdgeInsets.symmetric(horizontal: 8),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiRadius.xs),
        border: Border.all(
          color: selected ? c.accent : borderColor,
          width: selected ? 1.5 : 1,
        ),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (icon != null) ...[
            Icon(icon, size: 12, color: iconColor),
            const SizedBox(width: 4),
          ],
          Text(
            label,
            style: UiType.textStyle(
              12,
              weight: FontWeight.w600,
              color: fg,
              tnum: true,
            ),
          ),
          if (trailing != null) ...[
            const SizedBox(width: 4),
            Text(
              trailing!,
              style: UiType.textStyle(12, color: c.textMuted, tnum: true),
            ),
          ],
        ],
      ),
    );
    if (onTap == null) return chip;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(onTap: onTap, child: chip),
    );
  }
}

/// A bordered card holding rows (DESIGN.md §6.1: hairline only, no shadow).
class UiPanel extends StatelessWidget {
  const UiPanel({
    super.key,
    required this.child,
    this.padding = const EdgeInsets.symmetric(horizontal: 12),
  });

  final Widget child;
  final EdgeInsetsGeometry padding;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: padding,
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: child,
    );
  }
}

/// One option in [UiSegmented].
@immutable
class UiInputBox extends StatelessWidget {
  const UiInputBox({
    super.key,
    required this.controller,
    required this.focusNode,
    this.placeholder = '',
    this.width,
    this.obscure = false,
    this.error = false,
    this.onSubmitted,
    this.onChanged,
    this.prefix,
    this.suffix,
  });

  final TextEditingController controller;
  final FocusNode focusNode;
  final String placeholder;
  final double? width;
  final bool obscure;
  final bool error;
  final ValueChanged<String>? onSubmitted;
  final ValueChanged<String>? onChanged;
  final Widget? prefix;
  final Widget? suffix;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ListenableBuilder(
      listenable: focusNode,
      builder: (context, _) => GestureDetector(
        onTap: focusNode.requestFocus,
        child: MouseRegion(
          cursor: SystemMouseCursors.text,
          child: Container(
            width: width,
            height: 36,
            padding: const EdgeInsets.symmetric(horizontal: 12),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(UiRadius.button),
              border: Border.all(
                color: error
                    ? c.error
                    : (focusNode.hasFocus ? c.accent : c.borderInput),
                width: focusNode.hasFocus || error ? 1.5 : 1,
              ),
              boxShadow: focusNode.hasFocus
                  ? [BoxShadow(color: c.ring, spreadRadius: 2)]
                  : null,
            ),
            child: Row(
              children: [
                if (prefix != null) ...[prefix!, const SizedBox(width: 6)],
                Expanded(
                  child: UiPatternField(
                    controller: controller,
                    focusNode: focusNode,
                    placeholder: placeholder,
                    obscure: obscure,
                    onSubmitted: onSubmitted,
                    onChanged: onChanged,
                    style: UiType.textStyle(
                      13.5,
                      color: c.textStrong,
                      tnum: true,
                    ),
                  ),
                ),
                if (suffix != null) ...[const SizedBox(width: 6), suffix!],
              ],
            ),
          ),
        ),
      ),
    );
  }
}

enum UiSaveState { idle, saving, saved }

/// Text field with an inline Save that appears once the value changes (DESIGN.md §11.4).
class UiInlineSave extends StatefulWidget {
  const UiInlineSave({
    super.key,
    required this.initial,
    required this.onSave,
    this.width = 240,
    this.placeholder = '',
    this.validate,
    this.prefix,
    this.suffixText,
  });

  final String initial;
  final ValueChanged<String> onSave;
  final double width;
  final String placeholder;

  /// Returns an error line, or null when the value is fine.
  final String? Function(String)? validate;
  final String? prefix;
  final String? suffixText;

  @override
  State<UiInlineSave> createState() => _IcInlineSaveState();
}

class _IcInlineSaveState extends State<UiInlineSave> {
  late final _text = TextEditingController(text: widget.initial);
  final _focus = FocusNode();
  late String _saved = widget.initial;
  UiSaveState _state = UiSaveState.idle;
  String? _error;
  Timer? _t;

  @override
  void initState() {
    super.initState();
    _text.addListener(() => setState(() => _error = null));
  }

  @override
  void didUpdateWidget(UiInlineSave old) {
    super.didUpdateWidget(old);
    if (old.initial != widget.initial && _text.text == _saved) {
      _saved = widget.initial;
      _text.text = widget.initial;
    }
  }

  @override
  void dispose() {
    _t?.cancel();
    _text.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _save() {
    final v = _text.text.trim();
    final err = widget.validate?.call(v);
    if (err != null) {
      setState(() => _error = err);
      return;
    }
    setState(() => _state = UiSaveState.saving);
    _t = Timer(const Duration(milliseconds: 600), () {
      if (!mounted) return;
      widget.onSave(v);
      setState(() {
        _saved = v;
        _state = UiSaveState.saved;
      });
      _t = Timer(const Duration(seconds: 2), () {
        if (mounted) setState(() => _state = UiSaveState.idle);
      });
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final dirty = _text.text.trim() != _saved;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.end,
      mainAxisSize: MainAxisSize.min,
      children: [
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            UiInputBox(
              controller: _text,
              focusNode: _focus,
              width: widget.width,
              placeholder: widget.placeholder,
              error: _error != null,
              onSubmitted: (_) => _save(),
              prefix: widget.prefix == null
                  ? null
                  : Text(
                      widget.prefix!,
                      style: UiType.textStyle(13.5, color: c.textMuted),
                    ),
              suffix: widget.suffixText == null
                  ? null
                  : Text(
                      widget.suffixText!,
                      style: UiType.textStyle(13.5, color: c.textMuted),
                    ),
            ),
            SizedBox(
              width: 86,
              child: Align(
                alignment: Alignment.centerRight,
                child: switch (_state) {
                  UiSaveState.saving => Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const WorkingSpinner(size: 13),
                      const SizedBox(width: 6),
                      Text(
                        'Saving',
                        style: UiType.textStyle(13, color: c.textMuted),
                      ),
                    ],
                  ),
                  UiSaveState.saved => Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(LucideIcons.check, size: 14, color: c.done),
                      const SizedBox(width: 4),
                      Text(
                        'Saved',
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: c.textBody,
                        ),
                      ),
                    ],
                  ),
                  UiSaveState.idle =>
                    dirty
                        ? UiBtn(
                            label: 'Save',
                            primary: true,
                            small: true,
                            onTap: _save,
                          )
                        : null,
                },
              ),
            ),
          ],
        ),
        if (_error != null)
          Padding(
            padding: const EdgeInsets.only(top: 6, right: 86),
            child: Text(
              _error!,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w500,
                color: c.error,
              ),
            ),
          ),
      ],
    );
  }
}

enum UiKeyCapStyle { tactile, flat }

/// Keyboard key cap: tactile (shortcut lists) or flat (palette & footers),
/// per DESIGN.md §11.10. Inter, tabular figures.
class UiKeyCap extends StatelessWidget {
  const UiKeyCap(this.text, {super.key, this.style = UiKeyCapStyle.tactile});

  const UiKeyCap.flat(this.text, {super.key}) : style = UiKeyCapStyle.flat;

  final String text;
  final UiKeyCapStyle style;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    if (style == UiKeyCapStyle.flat) {
      return Container(
        constraints: const BoxConstraints(minWidth: 22),
        height: 22,
        padding: const EdgeInsets.symmetric(horizontal: 6),
        alignment: Alignment.center,
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          borderRadius: BorderRadius.circular(UiRadius.xs),
          border: Border.all(color: c.borderHairline),
        ),
        child: Text(
          text,
          style: UiType.textStyle(
            11.5,
            weight: FontWeight.w600,
            color: c.textBody,
            tnum: true,
          ),
        ),
      );
    }
    return Container(
      constraints: const BoxConstraints(minWidth: 26),
      height: 26,
      padding: const EdgeInsets.symmetric(horizontal: 7),
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.xs),
        border: Border(
          top: BorderSide(color: c.borderInput),
          left: BorderSide(color: c.borderInput),
          right: BorderSide(color: c.borderInput),
          bottom: BorderSide(color: c.borderInput, width: 2),
        ),
      ),
      child: Text(
        text,
        style: UiType.textStyle(
          12.5,
          weight: FontWeight.w600,
          color: c.textStrong,
          tnum: true,
        ),
      ),
    );
  }
}

/// Square icon button with hover fill and optional hover hint (DESIGN.md §11.2).
class UiIconBtn extends StatefulWidget {
  const UiIconBtn({
    super.key,
    required this.icon,
    required this.onTap,
    this.hint,
    this.size = 28,
    this.iconSize = 16,
    this.active = false,
  });

  final IconData icon;
  final VoidCallback? onTap;
  final String? hint;
  final double size;
  final double iconSize;
  final bool active;

  @override
  State<UiIconBtn> createState() => _IcIconBtnState();
}

class _IcIconBtnState extends State<UiIconBtn> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final btn = Semantics(
      container: true,
      button: true,
      enabled: widget.onTap != null,
      label: widget.hint,
      child: MouseRegion(
        cursor: widget.onTap == null
            ? MouseCursor.defer
            : SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiMotionTokens.fast,
            width: widget.size,
            height: widget.size,
            decoration: BoxDecoration(
              color: widget.active
                  ? c.accentTint
                  : _hover
                  ? c.selectedOverlay
                  : UiColors.transparent,
              borderRadius: BorderRadius.circular(UiRadius.sm),
            ),
            child: Icon(
              widget.icon,
              size: widget.iconSize,
              color: widget.active
                  ? c.accent
                  : (_hover ? c.textStrong : c.textMuted),
            ),
          ),
        ),
      ),
    );
    return widget.hint == null
        ? btn
        : UiHoverHint(label: widget.hint!, child: btn);
  }
}

/// Small label shown under (or above) a widget while hovered (DESIGN.md §10.8).
class UiHoverHint extends StatefulWidget {
  const UiHoverHint({
    super.key,
    required this.label,
    required this.child,
    this.above = false,
  });

  final String label;
  final Widget child;
  final bool above;

  @override
  State<UiHoverHint> createState() => _IcHoverHintState();
}

class _IcHoverHintState extends State<UiHoverHint> {
  final _portal = OverlayPortalController();
  final _link = LayerLink();
  Timer? _timer;
  bool _hovering = false;

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (Overlay.maybeOf(context) == null) return widget.child;
    final c = UiColors.of(context);
    return MouseRegion(
      onEnter: (_) {
        _hovering = true;
        _timer?.cancel();
        _timer = Timer(const Duration(milliseconds: 350), () {
          if (mounted && _hovering && !_portal.isShowing) _portal.show();
        });
      },
      onHover: (_) => _hovering = true,
      onExit: (_) {
        _hovering = false;
        _timer?.cancel();
        if (_portal.isShowing) _portal.hide();
      },
      child: CompositedTransformTarget(
        link: _link,
        child: OverlayPortal(
          controller: _portal,
          overlayChildBuilder: (_) => CompositedTransformFollower(
            link: _link,
            targetAnchor: widget.above
                ? Alignment.topCenter
                : Alignment.bottomCenter,
            followerAnchor: widget.above
                ? Alignment.bottomCenter
                : Alignment.topCenter,
            offset: Offset(0, widget.above ? -6 : 6),
            child: Align(
              alignment: widget.above
                  ? Alignment.bottomCenter
                  : Alignment.topCenter,
              widthFactor: 1,
              heightFactor: 1,
              child: IgnorePointer(
                child: Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 4,
                  ),
                  decoration: BoxDecoration(
                    color: c.isDark ? c.surfaceCard : c.surfaceInk,
                    borderRadius: BorderRadius.circular(UiRadius.xs),
                    border: c.isDark
                        ? Border.all(color: c.borderHairline)
                        : null,
                    boxShadow: UiShadows.sm(c),
                  ),
                  child: Text(
                    widget.label,
                    softWrap: false,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.surfacePage,
                    ),
                  ),
                ),
              ),
            ),
          ),
          child: widget.child,
        ),
      ),
    );
  }
}

/// Status line with an icon: raised hand = needs you, spinner = working,
/// check = done (DESIGN.md §11.12).

class UiStatusLine extends StatelessWidget {
  const UiStatusLine(
    this.text, {
    super.key,
    this.needsYou = false,
    this.working = false,
    this.done = false,
  });

  final String text;
  final bool needsYou;
  final bool working;
  final bool done;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        if (needsYou) const NeedsYouIcon(size: 14),
        if (working) const WorkingSpinner(size: 14),
        if (done) Icon(LucideIcons.check, size: 14, color: c.done),
        if (needsYou || working || done) const SizedBox(width: 6),
        Flexible(
          child: Text(
            text,
            style: UiType.textStyle(
              13,
              weight: needsYou ? FontWeight.w600 : FontWeight.w400,
              color: needsYou ? c.textStrong : c.textMuted,
            ),
          ),
        ),
      ],
    );
  }
}

/// Numbered step strip for multi-step sheet footers (DESIGN.md §10.10).
