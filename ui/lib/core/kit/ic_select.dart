import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../design/ic_icon.dart';
import '../design/ic_theme.dart';

@immutable
final class IcSelectOption {
  const IcSelectOption({required this.id, required this.label});

  final String id;
  final String label;
}

final class IcSelect extends StatefulWidget {
  const IcSelect({
    super.key,
    required this.label,
    required this.options,
    required this.onChanged,
    this.selectedId,
    this.enabled = true,
    this.showLabel = true,
    this.semanticsId,
  });

  final String label;
  final List<IcSelectOption> options;
  final ValueChanged<String>? onChanged;
  final String? selectedId;
  final bool enabled;
  final bool showLabel;
  final String? semanticsId;

  @override
  State<IcSelect> createState() => _IcSelectState();
}

final class _IcSelectState extends State<IcSelect> {
  final LayerLink _link = LayerLink();
  OverlayEntry? _entry;

  void _toggleMenu() {
    if (_entry != null) {
      _closeMenu();
      return;
    }
    final overlay = Overlay.maybeOf(context);
    if (overlay == null) return;
    final box = context.findRenderObject() as RenderBox?;
    final width = box?.size.width ?? 220;

    _entry = OverlayEntry(
      builder: (ctx) {
        final t = IcTheme.of(context);
        return Stack(
          children: [
            Positioned.fill(
              child: GestureDetector(
                behavior: HitTestBehavior.translucent,
                onTap: _closeMenu,
              ),
            ),
            CompositedTransformFollower(
              link: _link,
              showWhenUnlinked: false,
              offset: Offset(0, (box?.size.height ?? 36) + 4),
              child: IcTheme(
                data: t,
                child: Container(
                  width: width,
                  constraints: const BoxConstraints(maxHeight: 240),
                  padding: EdgeInsets.all(t.space.p4),
                  decoration: BoxDecoration(
                    color: t.colors.surface,
                    borderRadius: BorderRadius.circular(t.radii.card),
                    border: Border.all(color: t.colors.borderStrong),
                  ),
                  child: SingleChildScrollView(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        for (final opt in widget.options)
                          NakedButton(
                            onPressed: () {
                              _closeMenu();
                              widget.onChanged?.call(opt.id);
                            },
                            builder: (_, state, _) => Container(
                              padding: EdgeInsets.symmetric(
                                horizontal: t.space.p10,
                                vertical: t.space.p8,
                              ),
                              decoration: BoxDecoration(
                                color: opt.id == widget.selectedId
                                    ? t.colors.accentSoft
                                    : state.isHovered
                                    ? t.colors.recessed
                                    : const Color(0x00000000),
                                borderRadius: BorderRadius.circular(t.radii.sm),
                              ),
                              child: Row(
                                children: [
                                  Expanded(
                                    child: Text(
                                      opt.label,
                                      style: t.type.controlLabel.copyWith(
                                        color: opt.id == widget.selectedId
                                            ? t.colors.accent
                                            : t.colors.ink,
                                      ),
                                    ),
                                  ),
                                  if (opt.id == widget.selectedId)
                                    IcIcon(
                                      name: 'check',
                                      size: 14,
                                      color: t.colors.accent,
                                    ),
                                ],
                              ),
                            ),
                          ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ],
        );
      },
    );
    overlay.insert(_entry!);
  }

  void _closeMenu() {
    _entry?.remove();
    _entry = null;
  }

  @override
  void dispose() {
    _closeMenu();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final selected = widget.options
        .where((o) => o.id == widget.selectedId)
        .firstOrNull;
    final active = widget.enabled && widget.onChanged != null;

    return Semantics(
      identifier: widget.semanticsId,
      button: true,
      enabled: active,
      label: widget.label,
      value: selected?.label ?? widget.selectedId ?? '',
      child: LayoutBuilder(
        builder: (_, constraints) {
          final bounded = constraints.maxWidth.isFinite;
          final field = CompositedTransformTarget(
            link: _link,
            child: NakedButton(
              enabled: active,
              onPressed: _toggleMenu,
              builder: (_, state, _) => AnimatedContainer(
                duration: t.motion.micro,
                height: t.space.controlMd,
                padding: EdgeInsets.symmetric(horizontal: t.space.p12),
                decoration: BoxDecoration(
                  color: t.colors.surface,
                  borderRadius: BorderRadius.circular(t.radii.input),
                  border: Border.all(
                    color: state.isHovered
                        ? t.colors.borderStrong
                        : t.colors.border,
                  ),
                ),
                child: Row(
                  mainAxisSize: bounded ? MainAxisSize.max : MainAxisSize.min,
                  children: [
                    Expanded(
                      child: Text(
                        selected?.label ?? widget.selectedId ?? 'Select…',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: t.type.controlLabel,
                      ),
                    ),
                    IcIcon(
                      name: 'chevron-down',
                      size: 15,
                      color: t.colors.inkMuted,
                    ),
                  ],
                ),
              ),
            ),
          );

          final col = Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: bounded
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            spacing: t.space.p6,
            children: [
              if (widget.showLabel && widget.label.isNotEmpty)
                Text(
                  widget.label,
                  style: t.type.caption.copyWith(color: t.colors.ink),
                ),
              bounded
                  ? field
                  : ConstrainedBox(
                      constraints: const BoxConstraints(
                        minWidth: 180,
                        maxWidth: 248,
                      ),
                      child: field,
                    ),
            ],
          );

          return col;
        },
      ),
    );
  }
}
