
import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/brand_visuals.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart' show UiNodeTone, nodeToneOf;
import 'progress.dart';
import 'toast.dart' show UiTone;

enum UiBadgeTone {
  neutral,
  accent,
  success,
  warning,
  danger;

  /// Parses wire or node tone representations (`UiBadgeTone`, `UiNodeTone`,
  /// integer tone indices `0..3`, or string names such as `done`, `working`,
  /// `error`, `needs-you`, `idle`, `accent`, `success`, `warning`, `danger`).
  static UiBadgeTone fromWire(Object? raw) {
    if (raw is UiBadgeTone) return raw;
    if (raw is UiNodeTone) {
      return switch (raw) {
        UiNodeTone.done => UiBadgeTone.success,
        UiNodeTone.working => UiBadgeTone.warning,
        UiNodeTone.error => UiBadgeTone.danger,
        UiNodeTone.accent => UiBadgeTone.accent,
        UiNodeTone.neutral => UiBadgeTone.neutral,
      };
    }
    if (raw is String) {
      final norm = raw.trim().toLowerCase();
      if (norm == 'needs-you' || norm == 'needs_you' || norm == 'needsyou') {
        return UiBadgeTone.accent;
      }
      if (norm == 'idle' || norm == 'waiting' || norm == 'off') {
        return UiBadgeTone.neutral;
      }
      return fromWire(nodeToneOf(norm));
    }
    return switch (UiTone.fromWire(raw)) {
      UiTone.done => UiBadgeTone.success,
      UiTone.working => UiBadgeTone.warning,
      UiTone.error => UiBadgeTone.danger,
      UiTone.neutral => UiBadgeTone.neutral,
    };
  }
}

/// Mix-styled status and metadata badge unified across primitives and wire
/// nodes (`DESIGN.md` §2.5 & §11.8).
final class UiBadge extends StatelessWidget {
  const UiBadge({
    super.key,
    required this.label,
    this.tone = UiBadgeTone.neutral,
    this.icon,
    this.iconKey,
    this.dot = false,
    this.statusBadge = false,
    this.showToneIcon = false,
    this.semanticsId,
  });

  /// Creates a [UiBadge] from wire/node values (supporting string/int/enum
  /// tones, `BrandVisuals` `:` keys, `uiIcon` keys, and `DESIGN.md` §2.5 status
  /// icon pairing).
  factory UiBadge.fromWire({
    Key? key,
    required String label,
    Object? tone,
    String? icon,
    bool statusBadge = false,
    String? semanticsId,
  }) {
    final rawTone = tone is String ? tone.trim().toLowerCase() : '';
    final forceStatus =
        statusBadge ||
        rawTone == 'needs-you' ||
        rawTone == 'needs_you' ||
        rawTone == 'needsyou' ||
        rawTone == 'idle' ||
        rawTone == 'waiting' ||
        rawTone == 'off';
    return UiBadge(
      key: key,
      label: label,
      tone: UiBadgeTone.fromWire(tone),
      iconKey: icon,
      statusBadge: forceStatus,
      showToneIcon: true,
      semanticsId: semanticsId,
    );
  }

  final String label;
  final UiBadgeTone tone;
  final IconData? icon;
  final String? iconKey;
  final bool dot;

  /// True for status pills (`BadgeNode` / `needs-you` / `idle`), pairing
  /// `accent` with `hand` and `neutral` with `clock` per `DESIGN.md` §2.5.
  final bool statusBadge;

  /// When true, renders the default semantic icon for `success`, `warning`,
  /// and `danger` tones when no explicit [icon] or [iconKey] is provided.
  final bool showToneIcon;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    final (
      Color bg,
      Color fg,
      IconData? defaultIcon,
      bool spinDefault,
    ) = switch (tone) {
      UiBadgeTone.accent => (
        c.needsYouBg,
        c.needsYou,
        statusBadge ? LucideIcons.hand : null,
        false,
      ),
      UiBadgeTone.success => (
        c.doneBg,
        c.done,
        (statusBadge || showToneIcon) ? LucideIcons.check : null,
        false,
      ),
      UiBadgeTone.warning => (
        c.workingBg,
        c.working,
        (statusBadge || showToneIcon) ? LucideIcons.loaderCircle : null,
        statusBadge || showToneIcon,
      ),
      UiBadgeTone.danger => (
        c.errorBg,
        c.error,
        (statusBadge || showToneIcon) ? LucideIcons.triangleAlert : null,
        false,
      ),
      UiBadgeTone.neutral => (
        c.recessed,
        statusBadge ? c.idle : c.muted,
        statusBadge ? LucideIcons.clock : null,
        false,
      ),
    };

    final brandSpec = (iconKey != null && iconKey!.contains(':'))
        ? BrandVisuals.tryForIconKey(iconKey)
        : null;
    final customIcon =
        icon ??
        ((brandSpec == null && iconKey != null && iconKey!.isNotEmpty)
            ? uiIcon(iconKey!)
            : null);
    final glyph =
        brandSpec == null ? (customIcon ?? defaultIcon ?? (dot ? LucideIcons.circleCheck : null)) : null;
    final useSpinner =
        brandSpec == null &&
        ((customIcon == null && spinDefault) ||
            iconKey == 'loader-circle' ||
            iconKey == 'loader');

    final badge = Align(
      alignment: AlignmentDirectional.centerStart,
      widthFactor: 1,
      heightFactor: 1,
      child: Box(
        style: BoxStyler()
            .height(tokens.tagPillHeight)
            .color(bg)
            .padding(EdgeInsetsGeometryMix.symmetric(horizontal: 7))
            .borderRadius(BorderRadiusGeometryMix.circular(tokens.xs))
            .border(
              BoxBorderMix.all(
                BorderSideMix.color(fg.withValues(alpha: 0.25)).width(1.0),
              ),
            ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (brandSpec != null) ...[
              IcBrandIcon(spec: brandSpec, size: 12),
              const SizedBox(width: 4),
            ] else if (useSpinner) ...[
              WorkingSpinner(size: 12, color: fg),
              const SizedBox(width: 4),
            ] else if (glyph != null) ...[
              Icon(glyph, size: 12, color: fg),
              const SizedBox(width: 4),
            ],
            Flexible(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: fg,
                  tnum: true,
                ),
              ),
            ),
          ],
        ),
      ),
    );

    if (semanticsId == null) return badge;
    return Semantics(identifier: semanticsId, label: label, child: badge);
  }
}


enum TagTone { neutral, accent, done, working, error }

/// Compact status / metadata pill with optional icon.
class TagPill extends StatelessWidget {
  const TagPill({
    super.key,
    required this.label,
    this.tone = TagTone.neutral,
    this.icon,
  });

  final String label;
  final TagTone tone;
  final IconData? icon;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final (bg, fg) = switch (tone) {
      TagTone.neutral => (c.surfaceSunk, c.textMuted),
      TagTone.accent => (c.accentTint, c.accent),
      TagTone.done => (c.doneBg, c.done),
      TagTone.working => (c.workingBg, c.working),
      TagTone.error => (c.errorBg, c.error),
    };
    return Box(
      style: BoxStyler()
          .height(22)
          .padding(EdgeInsetsGeometryMix.symmetric(horizontal: 7))
          .color(bg)
          .borderRadius(BorderRadiusGeometryMix.circular(UiTokens.of(context).xs))
          .border(
            BoxBorderMix.all(
              BorderSideMix.color(fg.withValues(alpha: 0.25)).width(1.0),
            ),
          ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (icon != null) ...[
            Icon(icon, size: 12, color: fg),
            const SizedBox(width: 4),
          ],
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w600,
                color: fg,
                tnum: true,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// Canonical status taxonomy (`FigCraft` `Display/StatusChip`, `DESIGN.md` §1.6 & §2.5):
/// always pairs an explicit semantic glyph with a readable word — never a color dot.
enum IcStatusKind { done, working, needsYou, error, idle }

/// Semantic status chip (`FigCraft` `Display/StatusChip`).
final class UiStatusChip extends StatelessWidget {
  const UiStatusChip({
    super.key,
    required this.status,
    this.label,
    this.semanticsId,
  });

  final IcStatusKind status;
  final String? label;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final (UiBadgeTone tone, IconData? glyph, String defaultText) =
        switch (status) {
          IcStatusKind.done => (UiBadgeTone.success, LucideIcons.check, 'Done'),
          IcStatusKind.working => (UiBadgeTone.warning, null, 'Working'),
          IcStatusKind.needsYou => (
            UiBadgeTone.accent,
            LucideIcons.hand,
            'Needs you',
          ),
          IcStatusKind.error => (
            UiBadgeTone.danger,
            LucideIcons.triangleAlert,
            'Error',
          ),
          IcStatusKind.idle => (UiBadgeTone.neutral, LucideIcons.clock, 'Idle'),
        };
    return UiBadge(
      label: label ?? defaultText,
      tone: tone,
      icon: glyph,
      statusBadge: true,
      showToneIcon: true,
      semanticsId: semanticsId,
    );
  }
}

