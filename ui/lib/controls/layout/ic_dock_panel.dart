import 'package:flutter/widgets.dart';

final class IcDockPanel extends StatelessWidget {
  const IcDockPanel({
    super.key,
    required this.center,
    this.top,
    this.bottom,
    this.left,
    this.right,
    this.gap = 0,
  });

  final Widget center;
  final Widget? top;
  final Widget? bottom;
  final Widget? left;
  final Widget? right;
  final double gap;

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(
      builder: (_, constraints) {
        final boundedH = constraints.maxHeight.isFinite;
        final middle = Row(
          crossAxisAlignment: boundedH
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          spacing: gap,
          children: [
            ?left,
            Expanded(child: center),
            ?right,
          ],
        );
        return Column(
          mainAxisSize: boundedH ? MainAxisSize.max : MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: gap,
          children: [
            ?top,
            if (boundedH) Expanded(child: middle) else middle,
            ?bottom,
          ],
        );
      },
    );
  }
}
