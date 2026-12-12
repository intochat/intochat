import 'package:flutter/material.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/mix_tokens.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';

final class UiSegmentedOption<T> {
  const UiSegmentedOption({
    required this.value,
    required this.label,
    this.icon,
    this.enabled = true,
  });

  final T value;
  final String label;
  final IconData? icon;
  final bool enabled;
}

/// Mix-styled pill segmented control with recessed track and elevated active thumb.
final class UiSegmentedControl<T> extends StatelessWidget {
  const UiSegmentedControl({
    super.key,
    required this.options,
    required this.value,
    required this.onChanged,
    this.compact = false,
    this.expand = false,
    this.semanticsId,
  });

  final List<UiSegmentedOption<T>> options;
  final T value;
  final ValueChanged<T>? onChanged;
  final bool compact;
  final bool expand;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final isInteractive = onChanged != null;
    final vPad = compact ? tokens.p4 : tokens.p6;
    final hPad = compact ? tokens.p10 : tokens.p12;

    final track = Box(
      style: BoxStyler()
          .color(UiMixTokens.recessed())
          .padding(EdgeInsetsGeometryMix.all(3))
          .borderRadius(BorderRadiusGeometryMix.circular(tokens.controlRadius))
          .border(
            BoxBorderMix.all(
              BorderSideMix.color(c.inputBorder).width(1.0),
            ),
          ),
      child: Row(
        mainAxisSize: expand ? MainAxisSize.max : MainAxisSize.min,
        children: [
          for (var i = 0; i < options.length; i++)
            _buildSegment(
              index: i,
              option: options[i],
              c: c,
              tokens: tokens,
              type: type,
              isInteractive: isInteractive,
              vPad: vPad,
              hPad: hPad,
            ),
        ],
      ),
    );

    if (semanticsId == null) return track;
    return Semantics(identifier: semanticsId, child: track);
  }

  Widget _buildSegment({
    required int index,
    required UiSegmentedOption<T> option,
    required UiColors c,
    required UiTokens tokens,
    required UiTypeSet type,
    required bool isInteractive,
    required double vPad,
    required double hPad,
  }) {
    final selected = option.value == value;
    final enabled = isInteractive && option.enabled;
    final fg = selected ? c.strong : c.muted;

    final item = Semantics(
      selected: selected,
      child: NakedButton(
        enabled: enabled,
        semanticLabel: option.label,
        onPressed: enabled ? () => onChanged?.call(option.value) : null,
        builder: (context, buttonState, _) {
          final hovered = buttonState.isHovered && enabled;
          final focused = buttonState.isFocused && enabled;

          final segHeight = compact ? 26.0 : 30.0;
          var thumbStyle = BoxStyler()
              .height(segHeight)
              .padding(
                EdgeInsetsGeometryMix.symmetric(
                  horizontal: hPad,
                ),
              )
              .borderRadius(BorderRadiusGeometryMix.circular(tokens.radiusSmall))
              .color(
                selected
                    ? UiMixTokens.surface()
                    : hovered
                    ? c.hoverOverlay
                    : Colors.transparent,
              )
              .border(
                BoxBorderMix.all(
                  BorderSideMix.color(
                    focused
                        ? UiMixTokens.accent()
                        : selected
                        ? UiMixTokens.hairline()
                        : Colors.transparent,
                  ).width(focused ? 1.5 : 1.0),
                ),
              )
              .animate(
                AnimationConfig.curve(
                  duration: tokens.fast,
                  curve: tokens.ease,
                ),
              );

          if (selected) {
            for (final s in UiShadows.sm(c.ink)) {
              thumbStyle = thumbStyle.shadow(
                BoxShadowMix(
                  color: s.color,
                  blurRadius: s.blurRadius,
                  spreadRadius: s.spreadRadius,
                  offset: s.offset,
                ),
              );
            }
          }

          return Opacity(
            opacity: enabled ? 1.0 : 0.45,
            child: Box(
              key: ValueKey('ui_segmented_option_$index'),
              style: thumbStyle,
              child: Center(
                widthFactor: 1,
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    if (option.icon != null) ...[
                      Icon(option.icon, size: 14, color: fg),
                      SizedBox(width: tokens.p6),
                    ],
                    Flexible(
                      child: Text(
                        option.label,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          compact ? 12 : 13,
                          weight: selected ? FontWeight.w600 : FontWeight.w500,
                          color: fg,
                          tnum: true,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );

    return expand ? Expanded(child: item) : item;
  }
}

