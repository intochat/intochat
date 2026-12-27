import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import '../design/ic_icon.dart';
import '../design/ic_palette.dart';
import '../design/ic_theme.dart';

enum IcControlSize { sm, md, lg }

final class IcButton extends StatelessWidget {
  const IcButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.icon,
    this.tone = IcButtonTone.secondary,
    this.size = IcControlSize.md,
    this.semanticsId,
    this.loading = false,
    this.expand = false,
  });

  final String label;
  final VoidCallback? onPressed;
  final String? icon;
  final IcButtonTone tone;
  final IcControlSize size;
  final String? semanticsId;
  final bool loading;
  final bool expand;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = onPressed != null && !loading;
    final height = switch (size) {
      IcControlSize.sm => t.space.controlSm,
      IcControlSize.md => t.space.controlMd,
      IcControlSize.lg => t.space.controlLg,
    };

    return Semantics(
      identifier: semanticsId,
      button: true,
      enabled: enabled,
      label: label,
      child: NakedButton(
        enabled: enabled,
        onPressed: onPressed,
        builder: (context, state, _) {
          final surface = t.colors.buttonSurface(
            tone,
            hovered: state.isHovered,
            pressed: state.isPressed,
            enabled: enabled,
          );
          return AnimatedScale(
            scale: state.isPressed ? 0.988 : 1.0,
            duration: t.motion.micro,
            curve: t.motion.easeOut,
            child: AnimatedContainer(
              duration: t.motion.micro,
              curve: t.motion.easeOut,
              height: height,
              padding: EdgeInsets.symmetric(
                horizontal: size == IcControlSize.sm
                    ? t.space.p10
                    : t.space.p14,
              ),
              decoration: BoxDecoration(
                color: surface.fill,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: surface.border != null
                    ? Border.all(color: surface.border!)
                    : null,
                boxShadow: state.isFocused
                    ? [BoxShadow(color: t.colors.focusRing, spreadRadius: 2)]
                    : const [],
              ),
              child: Row(
                mainAxisSize: expand ? MainAxisSize.max : MainAxisSize.min,
                mainAxisAlignment: MainAxisAlignment.center,
                spacing: t.space.p8,
                children: [
                  if (icon != null && icon!.isNotEmpty)
                    IcIcon(name: icon!, size: 15, color: surface.ink),
                  Flexible(
                    child: Text(
                      loading ? 'Working…' : label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.controlLabel.copyWith(color: surface.ink),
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

final class IcIconButton extends StatelessWidget {
  const IcIconButton({
    super.key,
    required this.icon,
    required this.tooltip,
    required this.onPressed,
    this.tone = IcButtonTone.ghost,
    this.size = 32,
    this.semanticsId,
  });

  final String icon;
  final String tooltip;
  final VoidCallback? onPressed;
  final IcButtonTone tone;
  final double size;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = onPressed != null;
    return Semantics(
      identifier: semanticsId,
      button: true,
      enabled: enabled,
      label: tooltip,
      child: NakedButton(
        enabled: enabled,
        onPressed: onPressed,
        tooltip: tooltip,
        builder: (context, state, _) {
          final surface = t.colors.buttonSurface(
            tone,
            hovered: state.isHovered,
            pressed: state.isPressed,
            enabled: enabled,
          );
          return AnimatedScale(
            scale: state.isPressed ? 0.96 : 1.0,
            duration: t.motion.micro,
            curve: t.motion.easeOut,
            child: AnimatedContainer(
              duration: t.motion.micro,
              width: size,
              height: size,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: surface.fill,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: surface.border != null
                    ? Border.all(color: surface.border!)
                    : null,
              ),
              child: IcIcon(name: icon, size: 16, color: surface.ink),
            ),
          );
        },
      ),
    );
  }
}
