// Aligned with the IntoChat Warm Ink & Paper design language (DESIGN.md).
import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// A settings page's header: an optional back link, the page title
/// (30/800 Inter Display), one line under it, and an optional trailing action.
class UiSectionHeader extends StatelessWidget {
  const UiSectionHeader({
    super.key,
    required this.title,
    this.line,
    this.trailing,
    this.onBack,
    this.backLabel,
    this.danger = false,
    this.meta,
  });

  final String title;
  final String? line;
  final Widget? trailing;
  final VoidCallback? onBack;
  final String? backLabel;
  final bool danger;

  /// A line under [line] (status as icon + word, counts).
  final Widget? meta;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 28),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.end,
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                if (onBack != null)
                  UiBackLink(label: backLabel ?? 'Back', onTap: onBack!),
                Text(
                  title,
                  style: UiType.displayStyle(
                    30,
                    weight: FontWeight.w800,
                    color: danger ? c.error : c.textStrong,
                  ),
                ),
                if (line != null && line!.isNotEmpty) ...[
                  const SizedBox(height: 6),
                  _InlineCodeSubtitle(text: line!, colors: c),
                ],
                if (meta != null) ...[const SizedBox(height: 10), meta!],
              ],
            ),
          ),
          if (trailing != null) ...[const SizedBox(width: 16), trailing!],
        ],
      ),
    );
  }
}

/// "‹ Apps": the link back to the page a sub-page sits under.
class UiBackLink extends StatelessWidget {
  const UiBackLink({super.key, required this.label, required this.onTap});

  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 6),
      child: Semantics(
        button: true,
        label: label,
        child: MouseRegion(
          cursor: SystemMouseCursors.click,
          child: GestureDetector(
            onTap: onTap,
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.chevronLeft, size: 16, color: c.accent),
                Text(
                  label,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.accent,
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// Small UPPERCASE label above a group of rows (11.5/700).
class UiGroupLabel extends StatelessWidget {
  const UiGroupLabel(this.text, {super.key, this.trailing, this.first = false});

  final String text;
  final Widget? trailing;

  /// The first group on a page sits right under the header.
  final bool first;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: EdgeInsets.only(top: first ? 0 : 28, bottom: 8),
      child: Row(
        children: [
          Expanded(
            child: Text(
              text.toUpperCase(),
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w700,
                color: c.textMuted,
                letterSpacing: 0.6,
              ),
            ),
          ),
          ?trailing,
        ],
      ),
    );
  }
}

/// Two-column row: label and one help line on the left, the control on the
/// right, hairline above (none on the first row of a panel).
class UiSettingRow extends StatelessWidget {
  const UiSettingRow({
    super.key,
    required this.label,
    this.help,
    this.control,
    this.below,
    this.leading,
    this.labelTrailing,
    this.first = false,
  });

  final String label;
  final String? help;
  final Widget? control;

  /// Drawn right after the label (a tag chip such as "Person only"); the control stays at the trailing edge.
  final Widget? labelTrailing;

  /// Full-width content under the label row (lists, details).
  final Widget? below;
  final Widget? leading;
  final bool first;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final vPad = (tokens.cardPad - 4).clamp(10.0, 20.0);
    final labelColumn = Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Flexible(
              child: Text(
                label,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w500,
                  color: c.textStrong,
                ),
              ),
            ),
            if (labelTrailing != null) ...[
              const SizedBox(width: 8),
              Flexible(child: labelTrailing!),
            ],
          ],
        ),
        if (help != null && help!.isNotEmpty) ...[
          const SizedBox(height: 2),
          Text(help!, style: UiType.textStyle(13.5, color: c.textMuted)),
        ],
      ],
    );
    return Container(
      padding: EdgeInsets.symmetric(vertical: vPad, horizontal: tokens.cardPad),
      decoration: BoxDecoration(
        border: first ? null : Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final stackControl =
              control != null &&
              constraints.hasBoundedWidth &&
              constraints.maxWidth < 520;
          return Column(
            crossAxisAlignment: constraints.hasBoundedWidth
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: [
                  if (leading != null) ...[leading!, const SizedBox(width: 12)],
                  Expanded(child: labelColumn),
                  if (control != null && !stackControl) ...[
                    const SizedBox(width: 24),
                    ConstrainedBox(
                      constraints: BoxConstraints(
                        maxWidth: constraints.hasBoundedWidth
                            ? math.max(120, constraints.maxWidth * 0.55)
                            : double.infinity,
                      ),
                      child: control!,
                    ),
                  ],
                ],
              ),
              if (stackControl) ...[
                const SizedBox(height: 10),
                Align(
                  alignment: AlignmentDirectional.centerStart,
                  child: control!,
                ),
              ],
              if (below != null) ...[const SizedBox(height: 14), below!],
            ],
          );
        },
      ),
    );
  }
}

class _InlineCodeSubtitle extends StatelessWidget {
  const _InlineCodeSubtitle({required this.text, required this.colors});

  final String text;
  final UiColors colors;

  @override
  Widget build(BuildContext context) {
    final baseStyle = UiType.textStyle(15, color: colors.textMuted);
    if (!text.contains('`')) {
      return Text(text, style: baseStyle);
    }

    final parts = text.split('`');
    final spans = <InlineSpan>[];
    for (var i = 0; i < parts.length; i++) {
      final segment = parts[i];
      if (segment.isEmpty) continue;
      if (i.isOdd && i < parts.length - 1) {
        spans.add(
          WidgetSpan(
            alignment: PlaceholderAlignment.middle,
            child: Container(
              margin: const EdgeInsets.symmetric(horizontal: 2),
              padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1.5),
              decoration: BoxDecoration(
                color: colors.surfaceSunk,
                borderRadius: BorderRadius.circular(5),
                border: Border.all(color: colors.borderHairline),
              ),
              child: Text(
                segment,
                style: UiType.tabularStyle(
                  13,
                  weight: FontWeight.w600,
                  color: colors.textBody,
                ),
              ),
            ),
          ),
        );
      } else {
        spans.add(TextSpan(text: segment, style: baseStyle));
      }
    }

    return Text.rich(TextSpan(children: spans));
  }
}
