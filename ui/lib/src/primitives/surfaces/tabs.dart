
import 'package:flutter/material.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/mix_tokens.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';


/// Option B `naked_ui` (`NakedButton`) + `mix` Tabs control with roving
/// `←` / `→` keyboard navigation, horizontal overflow scrolling, active tab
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

