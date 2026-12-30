import 'package:flutter/widgets.dart';

/// Shared live-region wrapper for dynamic status and error messages
/// (WCAG 2.2 SC 4.1.3).
///
/// Keeps dynamic updates announced by screen readers without shifting keyboard
/// focus. For rapid state transitions (such as `Saving` -> `Saved`), keep this
/// widget mounted and update only its [child].
final class IcLiveStatus extends StatelessWidget {
  const IcLiveStatus({super.key, required this.child, this.label});

  final Widget child;
  final String? label;

  @override
  Widget build(BuildContext context) {
    return Semantics(
      liveRegion: true,
      container: true,
      label: label,
      child: child,
    );
  }
}
