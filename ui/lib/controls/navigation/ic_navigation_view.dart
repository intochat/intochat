import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_mobile_pill_dock.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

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
    this.compact = false,
    this.showCaret = true,
  });

  final List<NavItemUiModel> items;
  final Widget content;
  final double sidebarWidth;
  final String? searchKey;
  final String? searchValue;
  final String? searchPlaceholder;
  final ValueChanged<String>? onSearch;
  final ValueChanged<NavItemUiModel>? onSelectItem;
  final bool contentIsFullViewport;
  final bool compact;
  final bool showCaret;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final primaryItems = compact
        ? items
        : [
            for (final i in items)
              if (!i.danger) i,
          ];
    final pinnedDangerItems = compact
        ? const <NavItemUiModel>[]
        : [
            for (final i in items)
              if (i.danger) i,
          ];
    final paneRadius = BorderRadius.circular(t.radii.shellPane);

    return LayoutBuilder(
      builder: (ctx, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 1024.0;
        final railW = compact
            ? 56.0
            : maxW < 760
            ? math.min(sidebarWidth, math.max(176.0, maxW * 0.32))
            : sidebarWidth;

        final bodySheet = ClipRRect(
          borderRadius: paneRadius,
          child: Container(
            decoration: BoxDecoration(
              color: t.colors.canvas,
              borderRadius: paneRadius,
              border: Border.all(color: t.colors.border),
            ),
            child: contentIsFullViewport
                ? content
                : SingleChildScrollView(
                    padding: EdgeInsets.all(t.space.p24),
                    child: Align(
                      alignment: Alignment.topLeft,
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 920),
                        child: content,
                      ),
                    ),
                  ),
          ),
        );

        if (!compact && maxW < 560 && items.isNotEmpty) {
          return Container(
            color: t.colors.vellum,
            padding: EdgeInsets.all(t.space.p8),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p8,
              children: [
                Expanded(child: bodySheet),
                IcMobilePillDock(items: items, onSelectItem: onSelectItem),
              ],
            ),
          );
        }

        final sidebar = ClipRRect(
          borderRadius: paneRadius,
          child: Container(
            width: railW,
            decoration: BoxDecoration(
              color: t.colors.vellumSidebar,
              borderRadius: paneRadius,
              border: Border.all(color: t.colors.borderSpecular),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (!compact && onSearch != null)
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
                      for (final item in primaryItems) ...[
                        if (item.dividerBefore)
                          Padding(
                            padding: EdgeInsets.symmetric(vertical: t.space.p6),
                            child: const IcDivider(),
                          ),
                        _NavRow(
                          item: item,
                          compact: compact,
                          showCaret: showCaret,
                          onPressed: onSelectItem != null
                              ? () => onSelectItem!(item)
                              : null,
                        ),
                      ],
                    ],
                  ),
                ),
                if (pinnedDangerItems.isNotEmpty)
                  Padding(
                    padding: EdgeInsets.fromLTRB(
                      t.space.p8,
                      0,
                      t.space.p8,
                      t.space.p8,
                    ),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Padding(
                          padding: EdgeInsets.only(bottom: t.space.p6),
                          child: const IcDivider(),
                        ),
                        for (final item in pinnedDangerItems)
                          _NavRow(
                            item: item,
                            compact: false,
                            showCaret: showCaret,
                            onPressed: onSelectItem != null
                                ? () => onSelectItem!(item)
                                : null,
                          ),
                      ],
                    ),
                  ),
              ],
            ),
          ),
        );

        return Container(
          color: t.colors.vellum,
          padding: EdgeInsets.all(t.space.p10),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: t.space.p10,
            children: [
              sidebar,
              Expanded(child: bodySheet),
            ],
          ),
        );
      },
    );
  }
}

final class _NavRow extends StatelessWidget {
  const _NavRow({
    required this.item,
    required this.compact,
    required this.showCaret,
    this.onPressed,
  });

  final NavItemUiModel item;
  final bool compact;
  final bool showCaret;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final fg = item.danger
        ? t.colors.fault
        : item.selected
        ? t.colors.accent
        : t.colors.inkMuted;

    if (compact) {
      return Padding(
        padding: const EdgeInsets.only(bottom: 4),
        child: Center(
          child: NakedButton(
            onPressed: onPressed,
            semanticLabel: 'nav:${item.id}',
            builder: (_, state, _) => Container(
              width: 32,
              height: 32,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: item.selected
                    ? t.colors.accentSoft
                    : state.isHovered
                    ? t.colors.overlayHover
                    : const Color(0x00000000),
                borderRadius: BorderRadius.circular(t.radii.sm),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: item.icon.isNotEmpty
                  ? IcIcon(name: item.icon, size: 15, color: fg)
                  : Text(
                      item.label.isNotEmpty
                          ? item.label.substring(0, 1).toUpperCase()
                          : '?',
                      style: t.type.captionStrong.copyWith(color: fg),
                    ),
            ),
          ),
        ),
      );
    }

    return Padding(
      padding: const EdgeInsets.only(bottom: 2),
      child: NakedButton(
        onPressed: onPressed,
        semanticLabel: 'nav:${item.id}',
        builder: (_, state, _) => Container(
          padding: EdgeInsets.symmetric(
            horizontal: t.space.p10,
            vertical: t.space.p6,
          ),
          decoration: BoxDecoration(
            color: item.selected
                ? t.colors.accentSoft
                : state.isHovered
                ? t.colors.overlayHover
                : const Color(0x00000000),
            borderRadius: BorderRadius.circular(t.radii.sm),
            boxShadow: state.isFocused ? t.focusRing : const [],
          ),
          child: Row(
            spacing: t.space.p8,
            children: [
              if (showCaret && item.selected)
                Container(
                  width: 3,
                  height: 14,
                  decoration: BoxDecoration(
                    color: item.danger ? t.colors.fault : t.colors.accent,
                    borderRadius: BorderRadius.circular(t.radii.bar),
                  ),
                ),
              if (item.icon.isNotEmpty)
                IcIcon(name: item.icon, size: 15, color: fg),
              Expanded(
                child: Text(
                  item.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.controlLabel.copyWith(
                    color: item.danger
                        ? t.colors.fault
                        : item.selected
                        ? t.colors.accent
                        : t.colors.ink,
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
