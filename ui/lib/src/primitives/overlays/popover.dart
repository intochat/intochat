import 'package:flutter/material.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../surfaces/surface.dart';

/// Pure headless anchored popover primitive (`FigCraft` `Overlay/Popover`,
/// `DESIGN.md` §10.7) backed by `NakedPopover` + `Mix 2.5` `BoxStyler`.
final class UiPopover extends StatefulWidget {
  const UiPopover({
    super.key,
    required this.trigger,
    required this.popoverBuilder,
    this.controller,
    this.openOnTap = true,
    this.width,
    this.padding,
    this.positioning = const OverlayPositionConfig(
      side: OverlaySide.bottom,
      alignment: OverlayAlignment.start,
      sideOffset: 6,
    ),
    this.semanticsId,
  });

  final Widget trigger;
  final WidgetBuilder popoverBuilder;
  final MenuController? controller;
  final bool openOnTap;
  final double? width;
  final EdgeInsetsGeometry? padding;
  final OverlayPositionConfig positioning;
  final String? semanticsId;

  @override
  State<UiPopover> createState() => _UiPopoverState();
}

class _UiPopoverState extends State<UiPopover> {
  MenuController? _ownedController;

  MenuController get _effectiveController =>
      widget.controller ?? (_ownedController ??= MenuController());

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final shadows = UiShadows.lg(uiKitShadowBase(context));

    var style = BoxStyler()
        .color(c.surfaceElevated)
        .borderRadius(BorderRadiusGeometryMix.circular(tokens.card))
        .border(BoxBorderMix.all(BorderSideMix.color(c.borderHairline)))
        .shadows([
          for (final s in shadows)
            BoxShadowMix(
              color: s.color,
              blurRadius: s.blurRadius,
              spreadRadius: s.spreadRadius,
              offset: s.offset,
            ),
        ]);
    if (widget.width != null) {
      style = style.width(widget.width!);
    }

    final popover = NakedPopover(
      controller: _effectiveController,
      openOnTap: widget.openOnTap,
      positioning: widget.positioning,
      popoverBuilder: (ctx, _) => Box(
        style: style,
        child: Padding(
          padding: widget.padding ?? EdgeInsets.all(tokens.cardPad),
          child: widget.popoverBuilder(ctx),
        ),
      ),
      child: widget.trigger,
    );

    if (widget.semanticsId == null) return popover;
    return Semantics(identifier: widget.semanticsId, child: popover);
  }
}
