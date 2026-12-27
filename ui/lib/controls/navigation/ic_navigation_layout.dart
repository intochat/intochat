import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';

final class IcNavigationView extends StatelessWidget {
  const IcNavigationView({
    super.key,
    required this.items,
    required this.content,
    this.sidebarWidth = 248,
    this.searchKey,
    this.searchValue,
    this.searchPlaceholder,
    this.onSearch,
    this.onSelectItem,
    this.contentIsFullViewport = false,
  });

  final List<NavItemUiModel> items;
  final Widget content;
  final double sidebarWidth;
  final String? searchKey, searchValue, searchPlaceholder;
  final ValueChanged<String>? onSearch;
  final ValueChanged<NavItemUiModel>? onSelectItem;
  final bool contentIsFullViewport;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (ctx, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 1024.0;
        final railW = maxW < 760
            ? math.min(sidebarWidth, math.max(176.0, maxW * 0.32))
            : sidebarWidth;

        final sidebar = Container(
          width: railW,
          decoration: BoxDecoration(
            color: t.colors.rail,
            border: Border(right: BorderSide(color: t.colors.border)),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (onSearch != null)
                Padding(
                  padding: EdgeInsets.fromLTRB(
                    t.space.p12,
                    t.space.p12,
                    t.space.p12,
                    t.space.p8,
                  ),
                  child: IcTextBox(
                    semanticsId: searchKey,
                    kind: IcTextBoxKind.search,
                    value: searchValue,
                    placeholder: searchPlaceholder ?? 'Search…',
                    onChanged: onSearch,
                    onSubmitted: onSearch,
                  ),
                ),
              Expanded(
                child: ListView(
                  padding: EdgeInsets.all(t.space.p8),
                  children: [
                    for (final item in items) ...[
                      if (item.dividerBefore)
                        Padding(
                          padding: EdgeInsets.symmetric(vertical: t.space.p6),
                          child: const IcDivider(),
                        ),
                      _NavRow(
                        item: item,
                        onPressed: onSelectItem != null
                            ? () => onSelectItem!(item)
                            : null,
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ),
        );

        final body = ColoredBox(
          color: t.colors.canvas,
          child: contentIsFullViewport
              ? content
              : SingleChildScrollView(
                  padding: EdgeInsets.all(t.space.p24),
                  child: Align(
                    alignment: Alignment.topLeft,
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 780),
                      child: content,
                    ),
                  ),
                ),
        );

        return Row(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            sidebar,
            Expanded(child: body),
          ],
        );
      },
    );
  }
}

final class _NavRow extends StatelessWidget {
  const _NavRow({required this.item, this.onPressed});
  final NavItemUiModel item;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final fg = item.danger
        ? t.colors.fault
        : item.selected
        ? t.colors.ink
        : t.colors.inkMuted;
    return Padding(
      padding: const EdgeInsets.only(bottom: 2),
      child: NakedButton(
        onPressed: onPressed,
        semanticLabel: 'nav:${item.id}',
        builder: (_, state, _) => Container(
          padding: EdgeInsets.symmetric(
            horizontal: t.space.p10,
            vertical: t.space.p8,
          ),
          decoration: BoxDecoration(
            color: item.selected
                ? t.colors.surface
                : state.isHovered
                ? t.colors.surface.withValues(alpha: 0.6)
                : const Color(0x00000000),
            borderRadius: BorderRadius.circular(t.radii.button),
            border: Border.all(
              color: item.selected ? t.colors.border : const Color(0x00000000),
            ),
          ),
          child: Row(
            spacing: t.space.p8,
            children: [
              IcIcon(
                name: item.icon,
                size: 15,
                color: item.selected && !item.danger ? t.colors.accent : fg,
              ),
              Expanded(
                child: Text(
                  item.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.controlLabel.copyWith(
                    color: fg,
                    fontWeight: item.selected
                        ? FontWeight.w600
                        : FontWeight.w500,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

final class IcDockPanel extends StatelessWidget {
  const IcDockPanel({
    super.key,
    required this.center,
    this.top,
    this.bottom,
    this.left,
    this.right,
    this.gap = 0,
  });

  final Widget center;
  final Widget? top, bottom, left, right;
  final double gap;

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(
      builder: (_, constraints) {
        final boundedH = constraints.maxHeight.isFinite;
        final middle = Row(
          crossAxisAlignment: boundedH
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          spacing: gap,
          children: [
            ?left,
            Expanded(child: center),
            ?right,
          ],
        );
        return Column(
          mainAxisSize: boundedH ? MainAxisSize.max : MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: gap,
          children: [
            ?top,
            if (boundedH) Expanded(child: middle) else middle,
            ?bottom,
          ],
        );
      },
    );
  }
}

final class IcScrollViewer extends StatelessWidget {
  const IcScrollViewer({
    super.key,
    required this.child,
    this.maxContentWidth,
    this.padding = 0,
  });

  final Widget child;
  final double? maxContentWidth;
  final double padding;

  @override
  Widget build(BuildContext context) {
    Widget body = Padding(padding: EdgeInsets.all(padding), child: child);
    if (maxContentWidth != null && maxContentWidth! > 0) {
      body = Align(
        alignment: Alignment.topCenter,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: maxContentWidth!),
          child: body,
        ),
      );
    }
    return SingleChildScrollView(child: body);
  }
}

final class IcExpander extends StatefulWidget {
  const IcExpander({
    super.key,
    required this.title,
    required this.content,
    this.expanded = false,
    this.subtitle,
    this.icon,
    this.onToggle,
  });

  final String title;
  final Widget content;
  final bool expanded;
  final String? subtitle, icon;
  final VoidCallback? onToggle;

  @override
  State<IcExpander> createState() => _IcExpanderState();
}

final class _IcExpanderState extends State<IcExpander> {
  late bool _expanded = widget.expanded;

  @override
  void didUpdateWidget(IcExpander old) {
    super.didUpdateWidget(old);
    if (old.expanded != widget.expanded) _expanded = widget.expanded;
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          NakedButton(
            onPressed: () {
              setState(() => _expanded = !_expanded);
              widget.onToggle?.call();
            },
            builder: (_, _, _) => Padding(
              padding: EdgeInsets.all(t.space.p12),
              child: Row(
                spacing: t.space.p8,
                children: [
                  if (widget.icon != null)
                    IcIcon(
                      name: widget.icon!,
                      size: 15,
                      color: t.colors.accent,
                    ),
                  Expanded(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(widget.title, style: t.type.controlLabel),
                        if (widget.subtitle != null &&
                            widget.subtitle!.isNotEmpty)
                          Text(widget.subtitle!, style: t.type.caption),
                      ],
                    ),
                  ),
                  IcIcon(
                    name: _expanded ? 'chevron-down' : 'chevron-right',
                    size: 15,
                  ),
                ],
              ),
            ),
          ),
          if (_expanded)
            Container(
              padding: EdgeInsets.fromLTRB(
                t.space.p12,
                0,
                t.space.p12,
                t.space.p12,
              ),
              child: widget.content,
            ),
        ],
      ),
    );
  }
}

final class IcCommandBar extends StatelessWidget {
  const IcCommandBar({
    super.key,
    required this.primary,
    this.secondary = const [],
    this.onOverflow,
  });

  final List<Widget> primary, secondary;
  final VoidCallback? onOverflow;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p12,
        vertical: t.space.p6,
      ),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        border: Border(
          top: BorderSide(color: t.colors.border),
          bottom: BorderSide(color: t.colors.border),
        ),
      ),
      child: Row(
        spacing: t.space.p8,
        children: [
          Expanded(
            child: Wrap(
              spacing: t.space.p6,
              runSpacing: t.space.p6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: primary,
            ),
          ),
          if (secondary.isNotEmpty) ...[
            Container(width: 1, height: 18, color: t.colors.border),
            Wrap(
              spacing: t.space.p6,
              runSpacing: t.space.p6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: secondary,
            ),
          ],
          if (onOverflow != null)
            IcIconButton(
              icon: 'dots-three',
              tooltip: 'More commands',
              onPressed: onOverflow,
            ),
        ],
      ),
    );
  }
}

final class IcBreadcrumbBar extends StatelessWidget {
  const IcBreadcrumbBar({super.key, required this.segments, this.onSelect});

  final List<BreadcrumbItemUiModel> segments;
  final ValueChanged<String>? onSelect;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Wrap(
      spacing: t.space.p4,
      runSpacing: t.space.p4,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        for (var i = 0; i < segments.length; i++) ...[
          if (i > 0)
            IcIcon(name: 'chevron-right', size: 12, color: t.colors.inkMuted),
          NakedButton(
            onPressed: onSelect != null
                ? () => onSelect!(segments[i].id)
                : null,
            builder: (_, _, _) => Row(
              mainAxisSize: MainAxisSize.min,
              spacing: 4,
              children: [
                if (segments[i].icon != null)
                  IcIcon(name: segments[i].icon!, size: 13),
                Text(
                  segments[i].label,
                  style: i == segments.length - 1
                      ? t.type.controlLabel
                      : t.type.caption,
                ),
              ],
            ),
          ),
        ],
      ],
    );
  }
}

final class IcStatusBar extends StatelessWidget {
  const IcStatusBar({super.key, required this.leading, required this.trailing});

  final List<Widget> leading, trailing;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p12,
        vertical: t.space.p6,
      ),
      decoration: BoxDecoration(
        color: t.colors.rail,
        border: Border(top: BorderSide(color: t.colors.border)),
      ),
      child: Row(
        spacing: t.space.p8,
        children: [
          Expanded(
            child: Wrap(
              spacing: t.space.p10,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: leading,
            ),
          ),
          Wrap(
            spacing: t.space.p10,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: trailing,
          ),
        ],
      ),
    );
  }
}
