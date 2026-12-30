import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Shared form-field accessibility wrapper for Wave 4 input controls.
///
/// Renders optional [label], [helper], and [error] text around [child],
/// announcing non-empty [error] text through a live region ([IcLiveStatus] /
/// `Semantics(liveRegion: true)`) for WCAG 2.2 SC 3.3.1 (ARIA19) and SC 3.3.2
/// (G131).
///
/// Uses `Semantics(container: true, explicitChildNodes: true)` so the form
/// field groups its label, input control, sibling action buttons, and error
/// announcement without merging interactive child buttons into the text field
/// node.
final class IcFormField extends StatelessWidget {
  const IcFormField({
    super.key,
    this.label,
    this.helper,
    this.error,
    this.crossAxisAlignment = CrossAxisAlignment.stretch,
    required this.child,
  });

  final String? label;
  final String? helper;
  final String? error;
  final CrossAxisAlignment crossAxisAlignment;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasLabel = label != null && label!.isNotEmpty;
    final hasError = error != null && error!.isNotEmpty;
    final hasHelper = helper != null && helper!.isNotEmpty;

    return Semantics(
      container: true,
      explicitChildNodes: true,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: crossAxisAlignment,
        spacing: t.space.p6,
        children: [
          if (hasLabel)
            Text(label!, style: t.type.caption.copyWith(color: t.colors.ink)),
          child,
          if (hasError)
            IcLiveStatus(
              child: Text(
                error!,
                style: t.type.caption.copyWith(color: t.colors.fault),
              ),
            )
          else if (hasHelper)
            Text(helper!, style: t.type.caption),
        ],
      ),
    );
  }
}
