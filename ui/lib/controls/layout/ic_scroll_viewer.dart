import 'package:flutter/widgets.dart';

final class IcScrollViewer extends StatelessWidget {
  const IcScrollViewer({
    super.key,
    required this.child,
    this.maxContentWidth,
    this.padding = 0,
  });

  final Widget child;
  final double? maxContentWidth;
  final double padding;

  @override
  Widget build(BuildContext context) {
    Widget body = Padding(padding: EdgeInsets.all(padding), child: child);
    if (maxContentWidth != null && maxContentWidth! > 0) {
      body = Align(
        alignment: Alignment.topCenter,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: maxContentWidth!),
          child: body,
        ),
      );
    }
    return SingleChildScrollView(child: body);
  }
}
