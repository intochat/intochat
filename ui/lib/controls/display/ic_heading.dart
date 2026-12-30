import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Shared heading primitive exposing WCAG 1.3.1 heading semantics (`header: true`
/// and `headingLevel` 1–6) without altering visual typography tokens.
final class IcHeading extends StatelessWidget {
  const IcHeading({
    super.key,
    required this.text,
    this.level = 2,
    this.subtitle,
    this.subtitleStyle,
    this.style,
    this.maxLines,
    this.overflow,
    this.textAlign,
  });

  final String text;
  final int level;
  final String? subtitle;
  final TextStyle? subtitleStyle;
  final TextStyle? style;
  final int? maxLines;
  final TextOverflow? overflow;
  final TextAlign? textAlign;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final effectiveLevel = level.clamp(1, 6);
    final resolvedStyle =
        style ??
        switch (effectiveLevel) {
          1 => t.type.h1,
          2 => t.type.h2,
          _ => t.type.h3,
        };

    final heading = Semantics(
      header: true,
      headingLevel: effectiveLevel,
      child: Text(
        text,
        style: resolvedStyle,
        maxLines: maxLines,
        overflow: overflow,
        textAlign: textAlign,
      ),
    );

    if (subtitle == null || subtitle!.isEmpty) {
      return heading;
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: 2,
      children: [
        heading,
        Text(
          subtitle!,
          style: subtitleStyle ?? t.type.bodyMuted,
          maxLines: maxLines,
          overflow: overflow,
          textAlign: textAlign,
        ),
      ],
    );
  }
}
