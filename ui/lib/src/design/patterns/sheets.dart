// Ported from the design prototype (E:\intochat\design, packages/ui). Copied, not depended on.
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/ui_colors.dart';
import '../../theme/ui_shadows.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';
import 'controls.dart';

/// Lets any widget inside a window host open or close a modal sheet
/// (DESIGN.md §6.3 & §10.10).
class UiSheetScope extends InheritedWidget {
  const UiSheetScope({
    super.key,
    required this.showSheet,
    required this.closeSheet,
    required super.child,
  });

  final void Function(Widget sheet) showSheet;
  final VoidCallback closeSheet;

  static UiSheetScope of(BuildContext context) =>
      context.getInheritedWidgetOfExactType<UiSheetScope>()!;

  static UiSheetScope? maybeOf(BuildContext context) =>
      context.getInheritedWidgetOfExactType<UiSheetScope>();

  @override
  bool updateShouldNotify(UiSheetScope oldWidget) =>
      showSheet != oldWidget.showSheet || closeSheet != oldWidget.closeSheet;
}

/// Modal sheet frame: title, body, close button, optional footer (DESIGN.md §10.10).
/// Uses [onClose] when provided, or falls back to [UiSheetScope.maybeOf].
class UiSheetFrame extends StatelessWidget {
  const UiSheetFrame({
    super.key,
    required this.title,
    required this.child,
    this.width = 520,
    this.footer,
    this.onClose,
  });

  final String title;
  final Widget child;
  final double width;
  final Widget? footer;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final close = onClose ?? UiSheetScope.maybeOf(context)?.closeSheet;
    return GestureDetector(
      behavior: HitTestBehavior.opaque,
      onTap: () {},
      child: Container(
        width: width,
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(UiRadius.panel),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.xl(c),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 18, 14, 0),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      title,
                      style: UiType.displayStyle(20, color: c.textStrong),
                    ),
                  ),
                  UiIconBtn(icon: LucideIcons.x, hint: 'Close', onTap: close),
                ],
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(24, 12, 24, 20),
              child: child,
            ),
            if (footer != null)
              Container(
                padding: const EdgeInsets.fromLTRB(24, 14, 24, 16),
                decoration: BoxDecoration(
                  border: Border(top: BorderSide(color: c.borderHairline)),
                ),
                child: footer,
              ),
          ],
        ),
      ),
    );
  }
}

/// Confirmation sheet (DESIGN.md §10.10). With [typeToConfirm] the action button
/// stays disabled until the user types the exact phrase.
class UiConfirmSheet extends StatefulWidget {
  const UiConfirmSheet({
    super.key,
    required this.title,
    required this.body,
    required this.action,
    required this.onConfirm,
    this.onCancel,
    this.typeToConfirm,
    this.danger = true,
  });

  final String title;
  final String body;
  final String action;
  final VoidCallback onConfirm;
  final VoidCallback? onCancel;
  final String? typeToConfirm;
  final bool danger;

  @override
  State<UiConfirmSheet> createState() => _ConfirmSheetState();
}

class _ConfirmSheetState extends State<UiConfirmSheet> {
  final _text = TextEditingController();
  final _focus = FocusNode();

  @override
  void initState() {
    super.initState();
    _text.addListener(() => setState(() {}));
    if (widget.typeToConfirm != null) {
      WidgetsBinding.instance.addPostFrameCallback(
        (_) => _focus.requestFocus(),
      );
    }
  }

  @override
  void dispose() {
    _text.dispose();
    _focus.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final close = widget.onCancel ?? UiSheetScope.maybeOf(context)?.closeSheet;
    final ok =
        widget.typeToConfirm == null ||
        _text.text.trim() == widget.typeToConfirm;
    void go() {
      if (!ok) return;
      close?.call();
      widget.onConfirm();
    }

    return UiSheetFrame(
      title: widget.title,
      width: 460,
      onClose: close,
      footer: Row(
        mainAxisAlignment: MainAxisAlignment.end,
        children: [
          UiBtn(label: 'Cancel', onTap: close),
          const SizedBox(width: 8),
          UiBtn(
            label: widget.action,
            primary: true,
            danger: widget.danger,
            onTap: ok ? go : null,
          ),
        ],
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            widget.body,
            style: UiType.textStyle(14, color: c.textBody, height: 1.45),
          ),
          if (widget.typeToConfirm != null) ...[
            const SizedBox(height: 14),
            Text.rich(
              TextSpan(
                children: [
                  const TextSpan(text: 'Type '),
                  TextSpan(
                    text: widget.typeToConfirm,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w700,
                      color: c.textStrong,
                    ),
                  ),
                  const TextSpan(text: ' to confirm.'),
                ],
              ),
              style: UiType.textStyle(13, color: c.textMuted),
            ),
            const SizedBox(height: 8),
            UiInputBox(
              controller: _text,
              focusNode: _focus,
              onSubmitted: (_) => go(),
            ),
          ],
        ],
      ),
    );
  }
}
