import 'package:flutter/material.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../theme/app_tile.dart';
import 'focus_stops.dart';
import '../theme/brand_visuals.dart';
import '../theme/mix_tokens.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_icon.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'display_primitives.dart';

/// Unified WinUI 3 / macOS-grade selectable list & navigation item primitive
/// backed by `NakedButton` and Mix 2.5 `BoxStyler`:
/// - Soft tinted selection surface (`accentTint`) + crisp `3px` vertical left
///   accent indicator pill (never a blinding full-bleed neon bar!).
/// - Supports both compact Lucide glyphs and full squircle `IcAppIcon` brand
///   artwork (`BrandVisuals` / `ArtCraft` / `.NET Aspire`).
/// - Keyboard focus ring (`SelectionRing` + `Stop`) and optional trailing
///   semantic `UiBadge` or custom widget.
final class UiListItem extends StatelessWidget {
  const UiListItem({
    super.key,
    required this.title,
    this.subtitle,
    this.icon,
    this.showAppIcon = false,
    this.selected = false,
    this.enabled = true,
    this.badge,
    this.badgeTone,
    this.trailing,
    this.semanticsId,
    this.onTap,
  });

  final String title;
  final String? subtitle;
  final String? icon;
  final bool showAppIcon;
  final bool selected;
  final bool enabled;
  final String? badge;
  final String? badgeTone;
  final Widget? trailing;
  final String? semanticsId;
  final VoidCallback? onTap;

  bool _isRichAppIcon(String raw) {
    if (showAppIcon) return true;
    final lower = raw.trim().toLowerCase();
    return lower.startsWith('artcraft:') ||
        lower.startsWith('brand:') ||
        lower.startsWith('provider:') ||
        lower.startsWith('app:') ||
        BrandVisuals.pngAssetForId(lower) != null ||
        BrandVisuals.svgAssetForId(lower) != null ||
        IcAppIcon.builtInSpecs.containsKey(lower);
  }

  Widget? _buildLeading(BuildContext context, UiColors c, bool hasSubtitle) {
    final raw = icon?.trim() ?? '';
    if (raw.isEmpty) return null;

    if (_isRichAppIcon(raw)) {
      final cleanId = raw.contains(':') ? raw.split(':').last : raw;
      return IcAppIcon(
        appId: cleanId,
        icon: uiIcon(raw),
        size: hasSubtitle ? 34 : 26,
      );
    }

    final glyph = uiIcon(raw);
    if (glyph == null) return null;
    return Icon(glyph, size: 16, color: selected ? c.accent : c.muted);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final interactive = enabled && onTap != null;
    final cleanSub = subtitle?.trim() ?? '';
    final hasSubtitle = cleanSub.isNotEmpty;
    final leading = _buildLeading(context, c, hasSubtitle);
    final cleanBadge = badge?.trim() ?? '';

    final row = Stop(
      onActivate: interactive ? onTap : null,
      builder: (context, stopView) => FocusableActionDetector(
        enabled: interactive,
        child: NakedButton(
          enabled: interactive,
          semanticLabel: title,
          onPressed: interactive ? onTap : null,
          builder: (context, state, _) {
            final hovered = state.isHovered && interactive;
            final pressed = state.isPressed && interactive;
            final focused = state.isFocused && interactive;

            final fill = selected
                ? c.accentTint
                : pressed
                ? c.selectedOverlay
                : hovered
                ? c.hoverOverlay
                : Colors.transparent;

            final borderColor = selected
                ? c.accent.withValues(alpha: 0.24)
                : Colors.transparent;

            var style = BoxStyler()
                .padding(
                  EdgeInsetsGeometryMix.symmetric(
                    horizontal: tokens.controlPadXSm,
                    vertical: hasSubtitle
                        ? (tokens.rowHeight - 16).clamp(4.0, 12.0) / 2
                        : 0,
                  ),
                )
                .borderRadius(
                  BorderRadiusGeometryMix.all(UiMixTokens.controlRadius()),
                )
                .color(fill)
                .border(BoxBorderMix.all(BorderSideMix.color(borderColor)))
                .animate(
                  AnimationConfig.curve(
                    duration: tokens.fast,
                    curve: tokens.ease,
                  ),
                );
            if (!hasSubtitle) {
              style = style.height(tokens.rowHeight);
            }

          return SelectionRing(
            on: focused || stopView.selected,
            radius: tokens.controlRadius,
            child: Opacity(
              opacity: enabled ? 1.0 : 0.48,
              child: Stack(
                alignment: Alignment.centerLeft,
                children: [
                  Box(
                    style: style,
                    child: Row(
                      children: [
                        if (selected)
                          const SizedBox(width: 4)
                        else
                          const SizedBox.shrink(),
                        if (leading != null) ...[
                          leading,
                          const SizedBox(width: 10),
                        ],
                        Expanded(
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                title,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: type.body.copyWith(
                                  fontSize: 13,
                                  fontWeight: selected
                                      ? FontWeight.w600
                                      : FontWeight.w500,
                                  color: selected ? c.strong : c.body,
                                ),
                              ),
                              if (hasSubtitle) ...[
                                const SizedBox(height: 1),
                                Text(
                                  cleanSub,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: type.meta.copyWith(
                                    fontSize: 11.5,
                                    color: c.muted,
                                  ),
                                ),
                              ],
                            ],
                          ),
                        ),
                        if (cleanBadge.isNotEmpty) ...[
                          const SizedBox(width: 8),
                          UiBadge.fromWire(
                            label: cleanBadge,
                            tone: badgeTone ?? 'neutral',
                            statusBadge:
                                badgeTone != null &&
                                badgeTone!.trim().isNotEmpty &&
                                badgeTone!.trim().toLowerCase() != 'neutral',
                          ),
                        ],
                        if (trailing != null) ...[
                          const SizedBox(width: 8),
                          trailing!,
                        ],
                      ],
                    ),
                  ),
                  if (selected)
                    Positioned(
                      left: 3,
                      child: AnimatedContainer(
                        duration: tokens.fast,
                        curve: tokens.spring,
                        width: 3,
                        height: hasSubtitle ? 20 : 15,
                        decoration: BoxDecoration(
                          color: c.accent,
                          borderRadius: BorderRadius.circular(99),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          );
        },
        ),
      ),
    );

    if (semanticsId == null || semanticsId!.isEmpty) return row;
    return Semantics(
      identifier: semanticsId,
      selected: selected,
      enabled: enabled,
      container: true,
      explicitChildNodes: true,
      child: row,
    );
  }
}
