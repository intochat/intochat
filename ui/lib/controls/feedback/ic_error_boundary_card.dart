import 'dart:async';

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_empty_state.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_error_banner.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';

/// Pure Sovereign full-surface error boundary card with plain-language summary,
/// optional retry action, and expandable technical diagnostics.
final class IcErrorBoundaryCard extends StatelessWidget {
  const IcErrorBoundaryCard({
    super.key,
    required this.title,
    required this.summary,
    this.technicalDetails,
    this.statusCode,
    this.onRetry,
    this.retryLabel = 'Try again',
    this.icon = 'warning',
    this.framed = true,
  });

  final String title;
  final String summary;
  final String? technicalDetails;
  final int? statusCode;
  final VoidCallback? onRetry;
  final String retryLabel;
  final String icon;
  final bool framed;

  @override
  Widget build(BuildContext context) {
    final hasDetails =
        technicalDetails != null && technicalDetails!.trim().isNotEmpty;

    return IcEmptyState(
      title: title,
      body: summary,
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
            onPressed: () => unawaited(
              showIcErrorDiagnosticsDialog(
                context,
                summary: summary,
                technicalDetails: technicalDetails,
                statusCode: statusCode,
              ),
            ),
          ),
      ],
    );
  }
}
