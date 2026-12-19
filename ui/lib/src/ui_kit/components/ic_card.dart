import 'package:flutter/material.dart';

import '../tokens/ic_theme.dart';

/// Canonical UI Kit surface card backed directly by [IcTheme].
class IcCard extends StatelessWidget {
  const IcCard({
    super.key,
    required this.child,
    this.padding,
    this.elevated = false,
  });

  final Widget child;
  final EdgeInsetsGeometry? padding;
  final bool elevated;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: padding ?? EdgeInsets.all(t.spaceMd),
      decoration: BoxDecoration(
        color: elevated ? t.elevated : t.surface,
        borderRadius: BorderRadius.circular(t.radiusCard),
        border: Border.all(color: t.hairline),
      ),
      child: child,
    );
  }
}
