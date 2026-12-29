import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/friendly_error_banner.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_empty_state.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';

/// Full-surface error boundary card with plain-language summary, optional retry
/// action, and expandable technical diagnostics.
final class UiErrorBoundaryCard extends StatelessWidget {
  const UiErrorBoundaryCard({
    super.key,
    required this.title,
    required this.error,
    this.onRetry,
    this.retryLabel = 'Try again',
    this.icon = 'alert-circle',
    this.framed = true,
  });

  final String title;
  final FriendlyError error;
  final VoidCallback? onRetry;
  final String retryLabel;
  final String icon;
  final bool framed;

  @override
  Widget build(BuildContext context) {
    final hasDetails =
        error.technicalDetails != null &&
        error.technicalDetails!.trim().isNotEmpty;

    return IcEmptyState(
      title: title,
      body: error.summary,
      icon: icon,
      framed: framed,
      actions: [
        if (onRetry != null)
          IcButton(
            label: retryLabel,
            tone: IcButtonTone.primary,
            onPressed: onRetry,
          ),
        if (hasDetails)
          IcButton(
            label: 'Details',
            tone: IcButtonTone.secondary,
            onPressed: () =>
                unawaited(showErrorDiagnosticsDialog(context, error)),
          ),
      ],
    );
  }
}
