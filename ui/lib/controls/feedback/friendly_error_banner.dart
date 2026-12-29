import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_banner.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_modal_overlay.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Displays a plain-language error banner with optional retry and expandable
/// technical diagnostics for support.
final class FriendlyErrorBanner extends StatelessWidget {
  const FriendlyErrorBanner({
    super.key,
    required this.error,
    this.title,
    this.onRetry,
    this.onDismiss,
    this.retryLabel = 'Try again',
  });

  final FriendlyError error;
  final String? title;
  final VoidCallback? onRetry;
  final VoidCallback? onDismiss;
  final String retryLabel;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasDetails =
        error.technicalDetails != null &&
        error.technicalDetails!.trim().isNotEmpty;

    final actions = <Widget>[
      if (onRetry != null && error.retryable)
        IcButton(
          label: retryLabel,
          size: IcControlSize.sm,
          tone: IcButtonTone.secondary,
          onPressed: onRetry,
        ),
      if (hasDetails)
        IcButton(
          label: 'Details',
          size: IcControlSize.sm,
          tone: IcButtonTone.ghost,
          onPressed: () =>
              unawaited(showErrorDiagnosticsDialog(context, error)),
        ),
    ];

    return IcBanner(
      title: title,
      message: error.summary,
      tone: IcStatusTone.fault,
      icon: 'alert-circle',
      onDismiss: onDismiss,
      action: actions.isEmpty
          ? null
          : Row(
              mainAxisSize: MainAxisSize.min,
              spacing: t.space.p6,
              children: actions,
            ),
    );
  }
}

/// Opens a sovereign modal showing technical diagnostics with one-click copy.
Future<void> showErrorDiagnosticsDialog(
  BuildContext context,
  FriendlyError error, {
  String title = 'Technical details',
}) {
  final payload = _buildDiagnosticsPayload(error);
  return showGeneralDialog<void>(
    context: context,
    barrierDismissible: true,
    barrierLabel: 'Close technical details',
    barrierColor: const Color(0x00000000),
    transitionDuration: const Duration(milliseconds: 140),
    pageBuilder: (dialogContext, _, _) => _ErrorDiagnosticsModal(
      title: title,
      summary: error.summary,
      statusCode: error.statusCode,
      payload: payload,
      onClose: () => Navigator.of(dialogContext).pop(),
    ),
  );
}

String _buildDiagnosticsPayload(FriendlyError error) {
  final buffer = StringBuffer();
  buffer.writeln('Summary: ${error.summary}');
  if (error.statusCode != null) {
    buffer.writeln('Status: ${error.statusCode}');
  }
  final details = error.technicalDetails?.trim();
  if (details != null && details.isNotEmpty) {
    buffer.writeln();
    buffer.writeln(details);
  }
  return buffer.toString().trim();
}

final class _ErrorDiagnosticsModal extends StatefulWidget {
  const _ErrorDiagnosticsModal({
    required this.title,
    required this.summary,
    required this.payload,
    required this.onClose,
    this.statusCode,
  });

  final String title;
  final String summary;
  final int? statusCode;
  final String payload;
  final VoidCallback onClose;

  @override
  State<_ErrorDiagnosticsModal> createState() => _ErrorDiagnosticsModalState();
}

final class _ErrorDiagnosticsModalState extends State<_ErrorDiagnosticsModal> {
  bool _copied = false;

  Future<void> _copy() async {
    await Clipboard.setData(ClipboardData(text: widget.payload));
    if (!mounted) return;
    setState(() => _copied = true);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return IcModalOverlay(
      title: widget.title,
      width: 560,
      onClose: widget.onClose,
      content: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Text(widget.summary, style: t.type.body),
          if (widget.statusCode != null)
            Text(
              'Status code: ${widget.statusCode}',
              style: t.type.caption.copyWith(color: t.colors.inkMuted),
            ),
          ConstrainedBox(
            constraints: const BoxConstraints(maxHeight: 240),
            child: Container(
              padding: EdgeInsets.all(t.space.p10),
              decoration: BoxDecoration(
                color: t.colors.recessed,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: Border.all(color: t.colors.border),
              ),
              child: SingleChildScrollView(
                child: Text(
                  widget.payload,
                  style: t.type.caption.copyWith(color: t.colors.ink),
                ),
              ),
            ),
          ),
          Row(
            mainAxisAlignment: MainAxisAlignment.end,
            spacing: t.space.p8,
            children: [
              IcButton(
                label: _copied ? 'Copied' : 'Copy details',
                icon: _copied ? 'check' : 'copy',
                size: IcControlSize.sm,
                tone: IcButtonTone.secondary,
                onPressed: () => unawaited(_copy()),
              ),
              IcButton(
                label: 'Close',
                size: IcControlSize.sm,
                tone: IcButtonTone.primary,
                onPressed: widget.onClose,
              ),
            ],
          ),
        ],
      ),
    );
  }
}
