import 'dart:math' as math;
import 'dart:ui';

import 'package:flutter/material.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../theme/mix_tokens.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_icon.dart';
import '../theme/ui_shadows.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'breakpoints.dart';
import 'style.dart';
import 'ui_control_surface.dart';

// --- src/primitives/surface.dart ---
Color uiKitShadowBase(BuildContext context) =>
    Theme.of(context).brightness == Brightness.dark
    ? Colors.black
    : UiColors.of(context).strong;

/// Reusable WinUI 3 / visionOS Acrylic Frosted Glass surface driven directly
/// by [UiColors] and [UiTokens].
final class UiAcrylicSurface extends StatelessWidget {
  const UiAcrylicSurface({
    super.key,
    required this.child,
    this.borderRadius,
    this.radius,
    this.padding,
    this.strong = false,
    this.blurSigma,
    this.sigmaOverride,
    this.fillColor,
    this.color,
    this.borderColor,
    this.shadows,
    this.specularTop = false,
  });

  final Widget child;
  final BorderRadius? borderRadius;
  final double? radius;
  final EdgeInsetsGeometry? padding;
  final bool strong;
  final double? blurSigma;
  final double? sigmaOverride;
  final Color? fillColor;
  final Color? color;
  final Color? borderColor;
  final List<BoxShadow>? shadows;
  final bool specularTop;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final cardRadius = UiMixTokens.cardRadius.resolve(context).x;
    final effectiveRadius =
        borderRadius ?? BorderRadius.circular(radius ?? cardRadius);
    final sigma = sigmaOverride ?? blurSigma ?? c.blurSigma;
    final fill =
        color ?? fillColor ?? (strong ? c.surfaceGlassStrong : c.surface);
    final border = borderColor ?? (c.isGlass ? c.specularBorder : c.hairline);

    final box = Container(
      decoration: BoxDecoration(
        color: fill,
        borderRadius: effectiveRadius,
        border: Border.all(color: border),
        boxShadow: shadows,
      ),
      child: ClipRRect(
        borderRadius: effectiveRadius,
        child: Container(
          padding: padding,
          decoration: specularTop
              ? BoxDecoration(
                  border: Border(
                    top: BorderSide(
                      color: c.acrylicSpecularTop,
                      width: 1.0,
                    ),
                  ),
                )
              : null,
          child: child,
        ),
      ),
    );

    if (sigma <= 0) return box;

    return ClipRRect(
      borderRadius: effectiveRadius,
      child: BackdropFilter(
        filter: ImageFilter.blur(sigmaX: sigma, sigmaY: sigma),
        child: box,
      ),
    );
  }
}

/// Visual elevation tier for [UiMixSurface].
enum UiMixSurfaceVariant { card, elevated, recessed }

/// Alias for [UiMixSurface] (`FigCraft` `Card`).
typedef UiCard = UiMixSurface;

/// CodeConnect alias for [UiSheet] (`FigCraft` `Surface/SheetFrame`).
typedef UiSheetFrame = UiSheet;

/// Option B `mix` Surface primitive driven by [UiMixTokens], [UiColors], and
/// [UiTokens] for card, elevated, recessed, and glassmorphic containers.
final class UiMixSurface extends StatelessWidget {
  const UiMixSurface({
    super.key,
    required this.child,
    this.variant = UiMixSurfaceVariant.card,
    this.padding,
    this.radius,
    this.shadows,
    this.color,
    this.borderColor,
    this.blurSigma,
    this.style,
    this.semanticsId,
  });

  final Widget child;
  final UiMixSurfaceVariant variant;
  final EdgeInsetsGeometry? padding;
  final double? radius;
  final List<BoxShadow>? shadows;
  final Color? color;
  final Color? borderColor;
  final double? blurSigma;
  final UiStyleData? style;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final surfaceColor = UiMixTokens.surface.resolve(context);
    final recessedColor = UiMixTokens.recessed.resolve(context);
    final spaceMedium = math.max(0.0, UiMixTokens.spaceMedium.resolve(context));
    final cardPad = math.max(0.0, UiMixTokens.cardPad.resolve(context));
    final defaultPad = variant == UiMixSurfaceVariant.recessed
        ? spaceMedium
        : cardPad;
    final cardRadius = math.max(0.0, UiMixTokens.cardRadius.resolve(context).x);

    final styleShadows =
        shadows ??
        (style != null && style!.elevation != 'flat'
            ? UiStyleMapper.elevationShadows(colors, style!.elevation)
            : null);

    Widget surface;
    if (blurSigma != null ||
        colors.isGlass ||
        (styleShadows != null && styleShadows.isNotEmpty)) {
      final bg =
          color ??
          (style != null && style!.tone != 'default'
              ? UiStyleMapper.resolveToneBackground(colors, style!.tone)
              : switch (variant) {
                  UiMixSurfaceVariant.card => surfaceColor,
                  UiMixSurfaceVariant.elevated => surfaceColor,
                  UiMixSurfaceVariant.recessed => recessedColor,
                });
      final effectiveRadius = radius ?? style?.radius ?? cardRadius;
      final Color effectiveBorder =
          borderColor ??
          (colors.isGlass
              ? colors.specularBorder
              : UiMixTokens.hairline.resolve(context));
      surface = UiAcrylicSurface(
        radius: effectiveRadius,
        color: bg,
        borderColor: effectiveBorder,
        shadows: styleShadows ?? UiShadows.xs(colors),
        specularTop: variant != UiMixSurfaceVariant.recessed,
        padding:
            padding ??
            EdgeInsets.symmetric(
              horizontal: style?.paddingX ?? defaultPad,
              vertical: style?.paddingY ?? defaultPad,
            ),
        sigmaOverride: blurSigma ?? colors.blurSigma,
        child: child,
      );
    } else {
      final bg =
          color ??
          (style != null && style!.tone != 'default'
              ? UiStyleMapper.resolveToneBackground(colors, style!.tone)
              : switch (variant) {
                  UiMixSurfaceVariant.card => surfaceColor,
                  UiMixSurfaceVariant.elevated => colors.surfaceElevated,
                  UiMixSurfaceVariant.recessed => recessedColor,
                });
      final effectiveRadius = math.max(
        0.0,
        radius ?? style?.radius ?? cardRadius,
      );
      final borderRadius = BorderRadiusGeometryMix.circular(effectiveRadius);
      final effectiveBorder =
          borderColor ?? UiMixTokens.hairline.resolve(context);
      final px = math.max(0.0, style?.paddingX ?? defaultPad);
      final py = math.max(0.0, style?.paddingY ?? defaultPad);

      var boxStyle = BoxStyler()
          .color(bg)
          .borderRadius(borderRadius)
          .border(
            BoxBorderMix.all(BorderSideMix.color(effectiveBorder).width(1.0)),
          );

      if (padding == null) {
        boxStyle = boxStyle.padding(
          EdgeInsetsGeometryMix.symmetric(horizontal: px, vertical: py),
        );
      }

      if (variant == UiMixSurfaceVariant.elevated) {
        boxStyle = boxStyle.shadow(
          BoxShadowMix(
            color: colors.mixElevatedShadow,
            blurRadius: 12,
            offset: const Offset(0, 4),
          ),
        );
      } else if (variant == UiMixSurfaceVariant.card) {
        boxStyle = boxStyle.shadow(
          BoxShadowMix(
            color: colors.mixCardShadow,
            blurRadius: 3,
            offset: const Offset(0, 1),
          ),
        );
      }

      final innerChild = padding != null
          ? Padding(padding: padding!, child: child)
          : child;

      surface = Box(
        style: boxStyle,
        child: variant == UiMixSurfaceVariant.recessed
            ? innerChild
            : DecoratedBox(
                decoration: BoxDecoration(
                  borderRadius: BorderRadius.circular(effectiveRadius),
                  gradient: LinearGradient(
                    begin: Alignment.topCenter,
                    end: Alignment.bottomCenter,
                    stops: const [0.0, 0.06],
                    colors: [
                      colors.cardSpecularTop,
                      colors.cardSpecularBottom,
                    ],
                  ),
                ),
                child: innerChild,
              ),
      );
    }

    if (semanticsId == null) return surface;
    return Semantics(identifier: semanticsId, child: surface);
  }
}

// --- src/primitives/expander.dart ---
final class UiMixExpander extends StatelessWidget {
  const UiMixExpander({
    super.key,
    required this.header,
    required this.isExpanded,
    required this.onExpandedChanged,
    required this.body,
    this.subtitle = '',
    this.enabled = true,
    this.style = const UiStyleData(
      tone: 'card',
      paddingX: 14,
      paddingY: 12,
      radius: 10,
      motion: UiMotionPreset.standard,
    ),
    this.semanticsId,
  });

  final String header;
  final String subtitle;
  final bool isExpanded;
  final ValueChanged<bool> onExpandedChanged;
  final Widget body;
  final bool enabled;
  final UiStyleData style;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final duration = style.motion.duration;
    final curve = style.motion.curve;

    final card = Box(
      style: UiStyleMapper.boxStyler(context, style, isEnabled: enabled),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          NakedButton(
            enabled: enabled,
            onPressed: () => onExpandedChanged(!isExpanded),
            builder: (context, buttonState, _) {
              final hovered = buttonState.isHovered && enabled;
              final pressed = buttonState.isPressed && enabled;
              final focused = buttonState.isFocused && enabled;
              final resolved = style.resolve(
                hovered: hovered,
                pressed: pressed,
                focused: focused,
              );
              final headerBg = focused
                  ? UiMixTokens.accentTint()
                  : pressed
                  ? UiMixTokens.recessed()
                  : hovered
                  ? UiMixTokens.recessed().withValues(alpha: 0.6)
                  : Colors.transparent;

              return Box(
                style: BoxStyler()
                    .color(headerBg)
                    .borderRadius(
                      BorderRadiusGeometryMix.circular(tokens.radiusSmall),
                    )
                    .border(
                      BoxBorderMix.all(
                        BorderSideMix.color(
                          focused ? UiMixTokens.focus() : Colors.transparent,
                        ).width(focused ? 1.5 : 1.0),
                      ),
                    )
                    .animate(
                      AnimationConfig.curve(
                        duration: resolved.motion.duration,
                        curve: resolved.motion.curve,
                      ),
                    ),
                child: Row(
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            header,
                            style: TextStyle(
                              color: colors.strong,
                              fontSize: 14,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                          if (subtitle.isNotEmpty)
                            Text(
                              subtitle,
                              style: TextStyle(
                                color: colors.muted,
                                fontSize: 12,
                              ),
                            ),
                        ],
                      ),
                    ),
                    AnimatedRotation(
                      turns: isExpanded ? 0.5 : 0.0,
                      duration: duration,
                      curve: curve,
                      child: Icon(
                        uiIcon('chevron-down') ?? Icons.expand_more,
                        size: 18,
                        color: colors.muted,
                      ),
                    ),
                  ],
                ),
              );
            },
          ),
          AnimatedSize(
            duration: duration,
            curve: curve,
            alignment: Alignment.topCenter,
            child: isExpanded
                ? Padding(
                    padding: EdgeInsets.only(top: style.gap ?? 10),
                    child: body,
                  )
                : const SizedBox.shrink(),
          ),
        ],
      ),
    );

    if (semanticsId == null) return card;
    return Semantics(
      identifier: semanticsId,
      expanded: isExpanded,
      child: card,
    );
  }
}

// --- src/primitives/tabs.dart ---

/// Option B `naked_ui` (`NakedButton`) + `mix` Tabs control with roving
/// `â†` / `â†’` keyboard navigation, horizontal overflow scrolling, active tab
/// reveal, and disabled tab support.
final class UiMixTabs extends StatefulWidget {
  const UiMixTabs({
    super.key,
    required this.labels,
    required this.index,
    required this.onChanged,
    this.icons = const [],
    this.badges = const [],
    this.tabKeys = const [],
    this.disabled = const {},
  });

  final List<String> labels;
  final List<IconData?> icons;
  final List<String?> badges;
  final List<Key?> tabKeys;
  final int index;
  final ValueChanged<int> onChanged;
  final Set<int> disabled;

  @override
  State<UiMixTabs> createState() => _UiMixTabsState();
}

class _UiMixTabsState extends State<UiMixTabs> {
  static const _noneTabId = '__none__';
  static String _tabId(int index) => 'tab_$index';

  List<GlobalKey> _keys = [];

  @override
  void initState() {
    super.initState();
    _syncKeys();
    _reveal(Duration.zero);
  }

  void _syncKeys() {
    if (_keys.length != widget.labels.length) {
      _keys = [for (var i = 0; i < widget.labels.length; i++) GlobalKey()];
    }
  }

  @override
  void didUpdateWidget(UiMixTabs oldWidget) {
    super.didUpdateWidget(oldWidget);
    _syncKeys();
    if (oldWidget.index != widget.index ||
        oldWidget.labels.length != widget.labels.length) {
      final disableAnim = MediaQuery.disableAnimationsOf(context);
      _reveal(disableAnim ? Duration.zero : const Duration(milliseconds: 200));
    }
  }

  void _reveal(Duration duration) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || widget.index < 0 || widget.index >= _keys.length) return;
      final tab = _keys[widget.index].currentContext;
      if (tab == null) return;
      Scrollable.ensureVisible(
        tab,
        alignment: 0.5,
        duration: duration,
        curve: UiTokens.of(context).ease,
      );
    });
  }

  void _handleChanged(String tabId) {
    if (!tabId.startsWith('tab_')) return;
    final next = int.tryParse(tabId.substring(4));
    if (next == null ||
        next < 0 ||
        next >= widget.labels.length ||
        widget.disabled.contains(next)) {
      return;
    }
    widget.onChanged(next);
  }

  @override
  Widget build(BuildContext context) {
    _syncKeys();
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final selectedTabId =
        widget.index >= 0 && widget.index < widget.labels.length
        ? _tabId(widget.index)
        : _noneTabId;

    return NakedTabs(
      selectedTabId: selectedTabId,
      onChanged: _handleChanged,
      child: Box(
        style: BoxStyler()
            .color(UiMixTokens.recessed())
            .padding(EdgeInsetsGeometryMix.all(3))
            .borderRadius(
              BorderRadiusGeometryMix.all(UiMixTokens.controlRadius()),
            )
            .border(
              BoxBorderMix.all(
                BorderSideMix.color(UiMixTokens.hairline()).width(1.0),
              ),
            ),
        child: SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          primary: false,
          child: NakedTabBar(
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                for (var i = 0; i < widget.labels.length; i++) ...[
                  if (i > 0) const SizedBox(width: 2),
                  NakedTab(
                    key: _keys[i],
                    tabId: _tabId(i),
                    enabled: !widget.disabled.contains(i),
                    builder: (context, tabState, _) {
                      final active = tabState.isSelected;
                      final off = tabState.isDisabled;
                      final focused = tabState.isFocused;
                      final hovered = tabState.isHovered;
                      final tabIcon = i < widget.icons.length
                          ? widget.icons[i]
                          : null;
                      final tabBadge = i < widget.badges.length
                          ? widget.badges[i]?.trim()
                          : null;

                      final customTabKey = i < widget.tabKeys.length
                          ? widget.tabKeys[i]
                          : null;

                      return Opacity(
                        opacity: off ? 0.45 : 1.0,
                        child: Box(
                          key: customTabKey ?? ValueKey('ui_mix_tab_$i'),
                          style: BoxStyler()
                              .color(
                                active
                                    ? UiMixTokens.surface()
                                    : focused
                                    ? UiMixTokens.accentTint()
                                    : hovered && !off
                                    ? c.recessed.withValues(alpha: 0.6)
                                    : Colors.transparent,
                              )
                              .borderRadius(BorderRadiusGeometryMix.circular(7))
                              .padding(
                                EdgeInsetsGeometryMix.symmetric(
                                  vertical: 5,
                                  horizontal: 10,
                                ),
                              )
                              .border(
                                BoxBorderMix.all(
                                  BorderSideMix.color(
                                    focused
                                        ? UiMixTokens.focus()
                                        : active
                                        ? UiMixTokens.hairline()
                                        : Colors.transparent,
                                  ).width(focused ? 1.5 : 1.0),
                                ),
                              ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              if (tabIcon != null) ...[
                                Icon(
                                  tabIcon,
                                  size: 13.5,
                                  color: active ? c.accent : c.muted,
                                ),
                                const SizedBox(width: 6),
                              ],
                              Text(
                                widget.labels[i],
                                style: type.body.copyWith(
                                  fontSize: 12.5,
                                  color: active ? c.strong : c.muted,
                                  fontWeight: active
                                      ? FontWeight.w600
                                      : FontWeight.w500,
                                ),
                              ),
                              if (tabBadge != null && tabBadge.isNotEmpty) ...[
                                const SizedBox(width: 6),
                                Container(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 5,
                                    vertical: 1,
                                  ),
                                  decoration: BoxDecoration(
                                    color: active ? c.accentTint : c.recessed,
                                    borderRadius: BorderRadius.circular(99),
                                  ),
                                  child: Text(
                                    tabBadge,
                                    style: UiType.tabularStyle(
                                      11.5,
                                      weight: FontWeight.w600,
                                      color: active ? c.accent : c.muted,
                                    ),
                                  ),
                                ),
                              ],
                            ],
                          ),
                        ),
                      );
                    },
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}

// --- src/primitives/nav_bar.dart ---
final class UiNavBarItem {
  const UiNavBarItem({
    required this.id,
    required this.label,
    required this.icon,
    this.activeIcon,
    this.badgeCount,
    this.enabled = true,
  });

  final String id;
  final String label;
  final IconData icon;
  final IconData? activeIcon;
  final int? badgeCount;
  final bool enabled;
}

/// Mix-styled adaptive navigation bar:
/// - Bottom navigation bar on compact/mobile viewports (`width < compactBreakpoint`)
/// - Compact vertical navigation rail on medium/tablet+ viewports (`width >= compactBreakpoint`)
final class UiAdaptiveNavBar extends StatelessWidget {
  const UiAdaptiveNavBar({
    super.key,
    required this.items,
    required this.selectedIndex,
    required this.onSelected,
    this.compactBreakpoint = UiBreakpoints.compact,
    this.railWidth = 72,
    this.barHeight = 60,
    this.leading,
    this.trailing,
    this.semanticsId,
  });

  final List<UiNavBarItem> items;
  final int selectedIndex;
  final ValueChanged<int> onSelected;
  final double compactBreakpoint;
  final double railWidth;
  final double barHeight;
  final Widget? leading;
  final Widget? trailing;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final isCompact = MediaQuery.sizeOf(context).width < compactBreakpoint;

    final nav = isCompact
        ? _buildBottomBar(context, c, tokens, type)
        : _buildRail(c, tokens, type);

    if (semanticsId == null) return nav;
    return Semantics(identifier: semanticsId, child: nav);
  }

  Widget _buildBottomBar(
    BuildContext context,
    UiColors c,
    UiTokens tokens,
    UiTypeSet type,
  ) {
    final bottomInset = MediaQuery.viewPaddingOf(context).bottom;
    return Box(
      key: const ValueKey('ui_adaptive_nav_bottom'),
      style: BoxStyler()
          .color(UiMixTokens.surface())
          .padding(
            EdgeInsetsGeometryMix.fromLTRB(
              tokens.p8,
              0,
              tokens.p8,
              bottomInset,
            ),
          )
          .border(
            BorderMix(
              top: BorderSideMix.color(UiMixTokens.hairline()).width(1.0),
            ),
          ),
      child: SizedBox(
        height: barHeight,
        child: Row(
          mainAxisAlignment: MainAxisAlignment.spaceAround,
          children: [
            for (var i = 0; i < items.length; i++)
              Expanded(
                child: _buildItem(
                  index: i,
                  item: items[i],
                  c: c,
                  tokens: tokens,
                  type: type,
                  isRail: false,
                ),
              ),
          ],
        ),
      ),
    );
  }

  Widget _buildRail(UiColors c, UiTokens tokens, UiTypeSet type) {
    return Box(
      key: const ValueKey('ui_adaptive_nav_rail'),
      style: BoxStyler()
          .width(railWidth)
          .color(UiMixTokens.surface())
          .padding(
            EdgeInsetsGeometryMix.symmetric(
              vertical: tokens.p12,
              horizontal: tokens.p6,
            ),
          )
          .border(
            BorderMix(
              right: BorderSideMix.color(UiMixTokens.hairline()).width(1.0),
            ),
          ),
      child: SafeArea(
        right: false,
        child: Column(
          children: [
            if (leading != null) ...[leading!, SizedBox(height: tokens.p12)],
            Expanded(
              child: SingleChildScrollView(
                primary: false,
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    for (var i = 0; i < items.length; i++) ...[
                      if (i > 0) SizedBox(height: tokens.p6),
                      _buildItem(
                        index: i,
                        item: items[i],
                        c: c,
                        tokens: tokens,
                        type: type,
                        isRail: true,
                      ),
                    ],
                  ],
                ),
              ),
            ),
            if (trailing != null) ...[SizedBox(height: tokens.p12), trailing!],
          ],
        ),
      ),
    );
  }

  Widget _buildItem({
    required int index,
    required UiNavBarItem item,
    required UiColors c,
    required UiTokens tokens,
    required UiTypeSet type,
    required bool isRail,
  }) {
    final active = index == selectedIndex;
    final enabled = item.enabled;
    final fg = active ? c.accent : c.muted;

    final badge = item.badgeCount != null && item.badgeCount! > 0
        ? Positioned(
            right: -6,
            top: -4,
            child: Box(
              style: BoxStyler()
                  .color(UiMixTokens.error())
                  .padding(
                    EdgeInsetsGeometryMix.symmetric(horizontal: 4, vertical: 1),
                  )
                  .borderRadius(BorderRadiusGeometryMix.circular(tokens.pill)),
              child: Text(
                item.badgeCount! > 99 ? '99+' : '${item.badgeCount}',
                style: type.meta.copyWith(
                  fontSize: 12,
                  fontWeight: FontWeight.w700,
                  color: c.onAccent,
                  height: 1.1,
                ),
              ),
            ),
          )
        : null;

    return Semantics(
      selected: active,
      child: NakedButton(
        enabled: enabled,
        semanticLabel: item.label,
        onPressed: enabled ? () => onSelected(index) : null,
        builder: (context, buttonState, _) {
          final hovered = buttonState.isHovered && enabled;
          final focused = buttonState.isFocused && enabled;
          final bg = active
              ? UiMixTokens.accentTint()
              : hovered
              ? UiMixTokens.recessed().withValues(alpha: 0.7)
              : Colors.transparent;

          return Opacity(
            opacity: enabled ? 1.0 : 0.45,
            child: Box(
              key: ValueKey('ui_nav_item_${item.id}'),
              style: BoxStyler()
                  .color(bg)
                  .padding(
                    EdgeInsetsGeometryMix.symmetric(
                      horizontal: tokens.p6,
                      vertical: isRail ? tokens.p8 : tokens.p6,
                    ),
                  )
                  .borderRadius(
                    BorderRadiusGeometryMix.circular(tokens.controlRadius),
                  )
                  .border(
                    BoxBorderMix.all(
                      BorderSideMix.color(
                        focused ? UiMixTokens.focus() : Colors.transparent,
                      ).width(1.5),
                    ),
                  )
                  .animate(
                    AnimationConfig.curve(
                      duration: tokens.fast,
                      curve: tokens.ease,
                    ),
                  ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  Stack(
                    clipBehavior: Clip.none,
                    children: [
                      Icon(
                        active ? (item.activeIcon ?? item.icon) : item.icon,
                        size: 18,
                        color: fg,
                      ),
                      ?badge,
                    ],
                  ),
                  SizedBox(height: tokens.p2),
                  Text(
                    item.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: type.meta.copyWith(
                      fontSize: 12,
                      fontWeight: active ? FontWeight.w600 : FontWeight.w500,
                      color: fg,
                    ),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
  }
}

// --- src/primitives/sheet.dart ---
final class UiSheet extends StatelessWidget {
  const UiSheet({
    super.key,
    required this.child,
    this.title,
    this.subtitle,
    this.trailing,
    this.footer,
    this.showDragHandle = false,
    this.maxWidth = 520,
    this.padding,
    this.semanticsId,
  });

  final Widget child;
  final String? title;
  final String? subtitle;
  final Widget? trailing;
  final Widget? footer;
  final bool showDragHandle;
  final double maxWidth;
  final EdgeInsetsGeometry? padding;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final hasHeader =
        (title != null && title!.isNotEmpty) ||
        (subtitle != null && subtitle!.isNotEmpty) ||
        trailing != null;

    final content = ConstrainedBox(
      constraints: BoxConstraints(maxWidth: maxWidth),
      child: Box(
        style: BoxStyler()
            .color(c.elevated)
            .borderRadius(BorderRadiusGeometryMix.circular(tokens.modalRadius))
            .border(
              BoxBorderMix.all(BorderSideMix.color(c.hairline).width(1.0)),
            )
            .shadow(
              BoxShadowMix(
                color: c.ink.withValues(alpha: 0.16),
                blurRadius: 24,
                offset: const Offset(0, 8),
              ),
            ),
        child: Padding(
          padding: padding ?? EdgeInsets.all(tokens.sheetPad),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (showDragHandle) ...[
                Center(
                  child: Box(
                    style: BoxStyler()
                        .width(36)
                        .height(4)
                        .color(c.borderStrong)
                        .borderRadius(
                          BorderRadiusGeometryMix.circular(tokens.pill),
                        ),
                  ),
                ),
                SizedBox(height: tokens.p12),
              ],
              if (hasHeader) ...[
                Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          if (title != null && title!.isNotEmpty)
                            Text(
                              title!,
                              style: type.body.copyWith(
                                fontSize: 15,
                                fontWeight: FontWeight.w600,
                                color: c.strong,
                              ),
                            ),
                          if (subtitle != null && subtitle!.isNotEmpty) ...[
                            SizedBox(height: tokens.p4),
                            Text(subtitle!, style: type.meta),
                          ],
                        ],
                      ),
                    ),
                    if (trailing != null) ...[
                      SizedBox(width: tokens.p12),
                      trailing!,
                    ],
                  ],
                ),
                SizedBox(height: tokens.p16),
              ],
              Flexible(child: child),
              if (footer != null) ...[SizedBox(height: tokens.p16), footer!],
            ],
          ),
        ),
      ),
    );

    if (semanticsId == null) return content;
    return Semantics(
      identifier: semanticsId,
      scopesRoute: true,
      explicitChildNodes: true,
      child: content,
    );
  }
}

/// Presents an adaptive modal sheet:
/// - Bottom sheet on compact/mobile viewports (`width < compactBreakpoint`)
/// - Centered dialog (or right-aligned side sheet when [sideSheet] is true) on desktop
Future<T?> showUiSheet<T>({
  required BuildContext context,
  required WidgetBuilder builder,
  bool barrierDismissible = true,
  double compactBreakpoint = UiBreakpoints.compact,
  bool sideSheet = false,
}) {
  final width = MediaQuery.sizeOf(context).width;
  final isCompact = width < compactBreakpoint;

  if (isCompact) {
    return showModalBottomSheet<T>(
      context: context,
      isScrollControlled: true,
      isDismissible: barrierDismissible,
      enableDrag: barrierDismissible,
      backgroundColor: Colors.transparent,
      builder: (ctx) => SafeArea(
        top: false,
        child: Padding(
          padding: EdgeInsets.only(
            left: 8,
            right: 8,
            bottom: MediaQuery.viewInsetsOf(ctx).bottom + 8,
          ),
          child: builder(ctx),
        ),
      ),
    );
  }

  final tokens = UiTokens.of(context);
  return showGeneralDialog<T>(
    context: context,
    barrierDismissible: barrierDismissible,
    barrierLabel: MaterialLocalizations.of(context).modalBarrierDismissLabel,
    barrierColor: Colors.black.withValues(alpha: 0.45),
    transitionDuration: tokens.base,
    pageBuilder: (ctx, _, _) => SafeArea(
      child: Align(
        alignment: sideSheet ? Alignment.centerRight : Alignment.center,
        child: Padding(
          padding: EdgeInsets.all(tokens.sheetPad),
          child: Material(type: MaterialType.transparency, child: builder(ctx)),
        ),
      ),
    ),
    transitionBuilder: (ctx, animation, _, child) {
      final curved = CurvedAnimation(parent: animation, curve: tokens.ease);
      if (sideSheet) {
        return SlideTransition(
          position: Tween<Offset>(
            begin: const Offset(0.08, 0),
            end: Offset.zero,
          ).animate(curved),
          child: FadeTransition(opacity: curved, child: child),
        );
      }
      return FadeTransition(
        opacity: curved,
        child: ScaleTransition(
          scale: Tween<double>(begin: 0.96, end: 1.0).animate(curved),
          child: child,
        ),
      );
    },
  );
}
