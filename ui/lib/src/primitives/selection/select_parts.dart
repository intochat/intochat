part of 'select.dart';

extension _UiMixSelectRender<T> on _UiMixSelectState<T> {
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
          color: c.focus,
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
        .color(hovered ? c.recessed : c.surface)
        .height(tokens.inputHeight)
        .padding(EdgeInsetsGeometryMix.symmetric(horizontal: 12))
        .borderRadius(BorderRadiusGeometryMix.circular(radius))
        .border(
          BoxBorderMix.all(
            BorderSideMix.color(
              focused || state.isOpen ? c.accent : c.inputBorder,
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
