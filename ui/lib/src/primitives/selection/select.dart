import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/mix_tokens.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../inputs/text_field.dart';
import '../surfaces/surface.dart';

final class UiMixSelectItem<T> {
  const UiMixSelectItem(
    this.value,
    this.label, {
    this.enabled = true,
    this.detail,
  });

  final T value;
  final String label;
  final bool enabled;
  final String? detail;
}

/// Searchable combobox alias for [UiMixSelect], which provides inline search
/// filtering backed by `NakedSelect<T>` + `Mix 2.5`.
typedef UiMixCombobox<T> = UiMixSelect<T>;

/// Figma select backed by `NakedSelect<T>` + `NakedSelectOption<T>` and Mix 2.5
/// `BoxStyler`: a full-width 48 high box, radius 12, `inputBorder`, with a
/// 3 px `focus` ring. A null [onChanged] disables it. Lists over eight items
/// get a search box.
///
/// [itemBuilder] replaces the default row (label and detail); it receives the
/// width available for the row. [triggerBuilder] replaces the box, for callers
/// that supply their own trigger.
final class UiMixSelect<T> extends StatefulWidget {
  const UiMixSelect({
    super.key,
    required this.value,
    required this.items,
    required this.onChanged,
    this.label,
    this.hint,
    this.itemBuilder,
    this.triggerBuilder,
  });

  final T? value;
  final List<UiMixSelectItem<T>> items;
  final ValueChanged<T>? onChanged;
  final String? label;
  final String? hint;
  final Widget Function(
    BuildContext context,
    UiMixSelectItem<T> item,
    double width,
  )?
  itemBuilder;
  final Widget Function(BuildContext context, NakedSelectState<T> state)?
  triggerBuilder;

  @override
  State<UiMixSelect<T>> createState() => _UiMixSelectState<T>();
}

class _UiMixSelectState<T> extends State<UiMixSelect<T>> {
  final _search = TextEditingController();
  final _searchFocus = FocusNode();
  bool _isOpen = false;
  String _query = '';

  @override
  void dispose() {
    _search.dispose();
    _searchFocus.dispose();
    super.dispose();
  }

  void _handleOpenChanged(bool open) {
    if (_isOpen == open) return;
    if (open) {
      _search.clear();
      setState(() {
        _query = '';
        _isOpen = true;
      });
      if (widget.items.length > 8) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted && _isOpen) _searchFocus.requestFocus();
        });
      }
    } else {
      setState(() => _isOpen = false);
    }
  }

  void _choose(UiMixSelectItem<T> item) {
    if (!item.enabled) return;
    setState(() => _isOpen = false);
    widget.onChanged?.call(item.value);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    final matches = widget.items
        .where((item) => item.label.toLowerCase().contains(_query))
        .toList();
    final searchable = widget.items.length > 8;
    final selected = widget.items
        .where((item) => item.value == widget.value)
        .firstOrNull;
    final name = widget.label ?? widget.hint ?? '';
    final enabled = widget.onChanged != null;

    return LayoutBuilder(
      builder: (context, constraints) {
        final full = constraints.maxWidth.isFinite;
        final menuWidth = (full ? constraints.maxWidth : 280.0).clamp(
          240.0,
          480.0,
        );
        // Leading check column, overlay border/padding, and option padding.
        final rowWidth = menuWidth - (widget.value == null ? 36 : 64);

        final select = NakedSelect<T>(
          value: widget.value,
          enabled: enabled,
          open: _isOpen,
          onOpenChanged: _handleOpenChanged,
          semanticLabel: name.isEmpty ? null : name,
          semanticValue: selected?.label,
          positioning: const OverlayPositionConfig(
            side: OverlaySide.bottom,
            alignment: OverlayAlignment.start,
            sideOffset: 4,
          ),
          onChanged: enabled
              ? (next) {
                  if (next == null) return;
                  final match = widget.items
                      .where((item) => item.value == next && item.enabled)
                      .firstOrNull;
                  if (match != null) widget.onChanged?.call(match.value);
                }
              : null,
          overlayBuilder: (context, info) => DefaultTextStyle.merge(
            style: type.body,
            child: Box(
              style: _overlayStyle(context, c, tokens, menuWidth),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  if (searchable)
                    Padding(
                      padding: const EdgeInsets.fromLTRB(6, 6, 6, 4),
                      child: UiMixField(
                        label: '',
                        controller: _search,
                        focusNode: _searchFocus,
                        placeholder: 'Search options…',
                        leadingIcon: 'search',
                        clearable: true,
                        onChanged: (v) =>
                            setState(() => _query = v.trim().toLowerCase()),
                        onSubmitted: (_) {
                          final first = matches
                              .where((item) => item.enabled)
                              .firstOrNull;
                          if (first != null) _choose(first);
                        },
                      ),
                    ),
                  ConstrainedBox(
                    constraints: BoxConstraints(
                      maxHeight: MediaQuery.sizeOf(context).height * .55,
                    ),
                    child: SingleChildScrollView(
                      primary: false,
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          if (matches.isEmpty)
                            Padding(
                              padding: const EdgeInsets.all(16),
                              child: Semantics(
                                liveRegion: true,
                                child: const Text('No matching options'),
                              ),
                            ),
                          for (final item in matches)
                            NakedSelectOption<T>(
                              value: item.value,
                              enabled: item.enabled,
                              builder: (context, optionState, _) {
                                final lit =
                                    (optionState.isHovered ||
                                        optionState.isFocused) &&
                                    !optionState.isDisabled;
                                return Opacity(
                                  opacity: optionState.isDisabled ? 0.45 : 1.0,
                                  child: Box(
                                    style: BoxStyler()
                                        .color(
                                          lit
                                              ? c.accent
                                              : Colors.transparent,
                                        )
                                        .padding(
                                          EdgeInsetsGeometryMix.symmetric(
                                            horizontal: 10,
                                            vertical: 7,
                                          ),
                                        )
                                        .borderRadius(
                                          BorderRadiusGeometryMix.circular(
                                            tokens.xs,
                                          ),
                                        ),
                                    child: Row(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.center,
                                      children: [
                                        if (widget.value != null) ...[
                                          SizedBox(
                                            width: 18,
                                            child: optionState.isSelected
                                                ? Icon(
                                                    LucideIcons.check,
                                                    size: 14,
                                                    color: lit
                                                        ? c.onAccent
                                                        : c.accent,
                                                  )
                                                : null,
                                          ),
                                          const SizedBox(width: 8),
                                        ],
                                        Expanded(
                                          child:
                                              widget.itemBuilder?.call(
                                                context,
                                                item,
                                                rowWidth,
                                              ) ??
                                              _row(
                                                item,
                                                type,
                                                rowWidth,
                                                lit ? c.onAccent : c.strong,
                                                lit
                                                    ? c.onAccent.withValues(
                                                        alpha: 0.8,
                                                      )
                                                    : c.muted,
                                              ),
                                        ),
                                      ],
                                    ),
                                  ),
                                );
                              },
                            ),
                        ],
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ),
          builder: (context, selectState, _) => Opacity(
            opacity: enabled ? 1 : 0.45,
            child:
                widget.triggerBuilder?.call(context, selectState) ??
                _box(context, selected, full, selectState),
          ),
        );

        return Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: full && widget.triggerBuilder == null
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            if (widget.label != null && widget.label!.isNotEmpty) ...[
              ExcludeSemantics(
                child: Text(widget.label!, style: type.fieldLabel),
              ),
              const SizedBox(height: 7),
            ],
            select,
          ],
        );
      },
    );
  }

  BoxStyler _overlayStyle(
    BuildContext context,
    UiColors c,
    UiTokens tokens,
    double width,
  ) {
    final shadows = UiShadows.lg(uiKitShadowBase(context));
    return BoxStyler()
        .width(width)
        .color(c.surfaceElevated)
        .padding(EdgeInsetsGeometryMix.all(5))
        .borderRadius(BorderRadiusGeometryMix.circular(tokens.fieldRadius))
        .border(
          BoxBorderMix.all(
            BorderSideMix.color(c.borderInput).width(1.0),
          ),
        )
        .shadows([
          for (final s in shadows)
            BoxShadowMix(
              color: s.color,
              blurRadius: s.blurRadius,
              spreadRadius: s.spreadRadius,
              offset: s.offset,
            ),
        ]);
  }

  Widget _box(
    BuildContext context,
    UiMixSelectItem<T>? selected,
    bool full,
    NakedSelectState<T> state,
  ) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    final radius = tokens.controlRadius;
    final focused = state.isFocused;
    final hovered = state.isHovered;

    final boxShadows = <BoxShadowMix>[
      if (focused)
        BoxShadowMix(
          color: UiMixTokens.focus(),
          spreadRadius: 2.5,
          blurRadius: 0.0,
        ),
      for (final s in UiShadows.xs(uiKitShadowBase(context)))
        BoxShadowMix(
          color: s.color,
          blurRadius: s.blurRadius,
          spreadRadius: s.spreadRadius,
          offset: s.offset,
        ),
    ];

    var boxStyle = BoxStyler()
        .color(hovered ? UiMixTokens.recessed() : UiMixTokens.surface())
        .height(tokens.inputHeight)
        .padding(EdgeInsetsGeometryMix.symmetric(horizontal: 12))
        .borderRadius(BorderRadiusGeometryMix.circular(radius))
        .border(
          BoxBorderMix.all(
            BorderSideMix.color(
              focused || state.isOpen ? UiMixTokens.accent() : c.inputBorder,
            ).width(focused || state.isOpen ? 1.5 : 1.0),
          ),
        )
        .shadows(boxShadows)
        .animate(
          AnimationConfig.curve(duration: tokens.fast, curve: tokens.ease),
        );
    if (full) {
      boxStyle = boxStyle.width(double.infinity);
    }

    return Box(
      key: const ValueKey('ui_kit_select_box'),
      style: boxStyle,
      child: Row(
        mainAxisSize: full ? MainAxisSize.max : MainAxisSize.min,
        children: [
          Flexible(
            child: Text(
              selected?.label ?? widget.hint ?? '',
              overflow: TextOverflow.ellipsis,
              style: type.body.copyWith(
                color: selected == null ? c.subtle : c.strong,
              ),
            ),
          ),
          const SizedBox(width: 8),
          Icon(LucideIcons.chevronDown, size: 15, color: c.muted),
        ],
      ),
    );
  }

  Widget _row(
    UiMixSelectItem<T> item,
    UiTypeSet type,
    double width, [
    Color? labelColor,
    Color? detailColor,
  ]) => SizedBox(
    width: width,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          item.label,
          style: labelColor == null
              ? type.menuItem
              : type.menuItem.copyWith(color: labelColor),
        ),
        if (item.detail != null)
          Text(
            item.detail!,
            style: detailColor == null
                ? type.meta
                : type.meta.copyWith(color: detailColor),
          ),
      ],
    ),
  );
}

