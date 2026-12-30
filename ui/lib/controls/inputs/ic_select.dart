import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcSelectOption {
  const IcSelectOption({
    required this.id,
    required this.label,
    this.icon,
    this.subtitle,
  });

  final String id;
  final String label;
  final String? icon;
  final String? subtitle;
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
    this.searchable = false,
    this.semanticsId,
  });

  final String label;
  final List<IcSelectOption> options;
  final ValueChanged<String>? onChanged;
  final String? selectedId;
  final bool enabled;
  final bool showLabel;
  final bool searchable;
  final String? semanticsId;

  @override
  State<IcSelect> createState() => _IcSelectState();
}

final class _IcSelectState extends State<IcSelect> {
  final LayerLink _link = LayerLink();
  final TextEditingController _searchController = TextEditingController();
  final FocusNode _searchFocus = FocusNode();
  OverlayEntry? _entry;
  bool _isOpen = false;

  void _toggleMenu() {
    if (_entry != null) {
      _closeMenu();
      return;
    }
    final overlay = Overlay.maybeOf(context);
    if (overlay == null) return;
    final box = context.findRenderObject() as RenderBox?;
    final width = box?.size.width ?? 220;
    _searchController.clear();

    _entry = OverlayEntry(
      builder: (ctx) {
        final t = IcTheme.of(context);
        final popupBg = t.brightness == Brightness.dark
            ? t.colors.surfaceElevated
            : t.colors.surface;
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
                child: StatefulBuilder(
                  builder: (_, setOverlayState) {
                    final query = _searchController.text.trim().toLowerCase();
                    final visible = query.isEmpty
                        ? widget.options
                        : widget.options
                              .where(
                                (o) => o.label.toLowerCase().contains(query),
                              )
                              .toList(growable: false);
                    return Container(
                      width: width,
                      constraints: const BoxConstraints(maxHeight: 280),
                      padding: EdgeInsets.all(t.space.p4),
                      decoration: BoxDecoration(
                        color: popupBg,
                        borderRadius: BorderRadius.circular(t.radii.card),
                        border: Border.all(color: t.colors.borderStrong),
                        boxShadow: t.elevation.xl,
                      ),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          if (widget.searchable)
                            Padding(
                              padding: EdgeInsets.fromLTRB(
                                t.space.p4,
                                t.space.p4,
                                t.space.p4,
                                t.space.p6,
                              ),
                              child: Container(
                                height: 30,
                                padding: EdgeInsets.symmetric(
                                  horizontal: t.space.p8,
                                ),
                                decoration: BoxDecoration(
                                  color: t.colors.recessed,
                                  borderRadius: BorderRadius.circular(
                                    t.radii.input,
                                  ),
                                  border: Border.all(color: t.colors.border),
                                ),
                                child: Row(
                                  spacing: t.space.p6,
                                  children: [
                                    IcIcon(
                                      name: 'search',
                                      size: 13,
                                      color: t.colors.inkMuted,
                                    ),
                                    Expanded(
                                      child: Stack(
                                        alignment: Alignment.centerLeft,
                                        children: [
                                          if (_searchController.text.isEmpty)
                                            IgnorePointer(
                                              child: Text(
                                                'Filter options...',
                                                style: t.type.caption.copyWith(
                                                  color: t.colors.inkSubtle,
                                                ),
                                              ),
                                            ),
                                          IcEditableText(
                                            controller: _searchController,
                                            focusNode: _searchFocus,
                                            autofocus: true,
                                            style: t.type.body,
                                            cursorColor: t.colors.accent,
                                            backgroundCursorColor:
                                                t.colors.border,
                                            selectionColor: t.colors.accentSoft,
                                            onChanged: (_) =>
                                                setOverlayState(() {}),
                                          ),
                                        ],
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            ),
                          Flexible(
                            child: SingleChildScrollView(
                              child: Column(
                                mainAxisSize: MainAxisSize.min,
                                crossAxisAlignment: CrossAxisAlignment.stretch,
                                children: [
                                  for (final opt in visible)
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
                                              ? t.colors.overlayHover
                                              : const Color(0x00000000),
                                          borderRadius: BorderRadius.circular(
                                            t.radii.sm,
                                          ),
                                        ),
                                        child: Row(
                                          spacing: t.space.p8,
                                          children: [
                                            if (opt.icon != null &&
                                                opt.icon!.isNotEmpty)
                                              IcIcon(
                                                name: opt.icon!,
                                                size: 14,
                                                color:
                                                    opt.id == widget.selectedId
                                                    ? t.colors.accent
                                                    : t.colors.inkMuted,
                                              ),
                                            Expanded(
                                              child: Column(
                                                mainAxisSize: MainAxisSize.min,
                                                crossAxisAlignment:
                                                    CrossAxisAlignment.start,
                                                children: [
                                                  Text(
                                                    opt.label,
                                                    style: t.type.controlLabel
                                                        .copyWith(
                                                          color:
                                                              opt.id ==
                                                                  widget
                                                                      .selectedId
                                                              ? t.colors.accent
                                                              : t.colors.ink,
                                                        ),
                                                  ),
                                                  if (opt.subtitle != null &&
                                                      opt.subtitle!.isNotEmpty)
                                                    Text(
                                                      opt.subtitle!,
                                                      maxLines: 1,
                                                      overflow:
                                                          TextOverflow.ellipsis,
                                                      style: t.type.caption
                                                          .copyWith(
                                                            color: t
                                                                .colors
                                                                .inkMuted,
                                                          ),
                                                    ),
                                                ],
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
                                  if (visible.isEmpty)
                                    Padding(
                                      padding: EdgeInsets.all(t.space.p10),
                                      child: Text(
                                        'No matches',
                                        style: t.type.caption,
                                      ),
                                    ),
                                ],
                              ),
                            ),
                          ),
                        ],
                      ),
                    );
                  },
                ),
              ),
            ),
          ],
        );
      },
    );
    overlay.insert(_entry!);
    setState(() => _isOpen = true);
  }

  void _closeMenu({bool notify = true}) {
    _entry?.remove();
    _entry = null;
    if (notify && mounted && _isOpen) {
      setState(() => _isOpen = false);
    } else {
      _isOpen = false;
    }
  }

  @override
  void dispose() {
    _closeMenu(notify: false);
    _searchController.dispose();
    _searchFocus.dispose();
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
              builder: (_, state, _) {
                final highlighted = _isOpen || state.isFocused;
                return AnimatedContainer(
                  duration: t.motion.micro,
                  height: t.space.controlMd,
                  padding: EdgeInsets.symmetric(horizontal: t.space.p12),
                  decoration: BoxDecoration(
                    color: t.colors.surface,
                    borderRadius: BorderRadius.circular(t.radii.input),
                    border: Border.all(
                      color: highlighted
                          ? t.colors.accent
                          : t.colors.borderStrong,
                      width: highlighted ? 1.5 : 1.0,
                    ),
                    boxShadow: highlighted ? t.focusRing : const [],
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
                        name: 'caret-down',
                        size: 14,
                        color: t.colors.inkMuted,
                      ),
                    ],
                  ),
                );
              },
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
