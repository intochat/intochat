import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_banner.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_modal_overlay.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Pure Sovereign error banner with optional retry and expandable technical
/// diagnostics modal. Takes plain presentation data with zero transport deps.
final class IcErrorBanner extends StatelessWidget {
  const IcErrorBanner({
    super.key,
    required this.summary,
    this.technicalDetails,
    this.statusCode,
    this.retryable = true,
    this.title,
    this.onRetry,
    this.onDismiss,
    this.onOpenDocs,
    this.onReportIssue,
    this.retryLabel = 'Try again',
  });

  final String summary;
  final String? technicalDetails;
  final int? statusCode;
  final bool retryable;
  final String? title;
  final VoidCallback? onRetry;
  final VoidCallback? onDismiss;
  final VoidCallback? onOpenDocs;
  final VoidCallback? onReportIssue;
  final String retryLabel;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasDetails =
        technicalDetails != null && technicalDetails!.trim().isNotEmpty;

    final actions = <Widget>[
      if (onRetry != null && retryable)
        IcButton(
          label: retryLabel,
          size: IcControlSize.sm,
          tone: IcButtonTone.secondary,
          onPressed: onRetry,
        ),
      if (onOpenDocs != null)
        IcButton(
          label: 'Docs',
          icon: 'book-open',
          size: IcControlSize.sm,
          tone: IcButtonTone.ghost,
          onPressed: onOpenDocs,
        ),
      if (onReportIssue != null)
        IcButton(
          label: 'Report Issue',
          icon: 'bug',
          size: IcControlSize.sm,
          tone: IcButtonTone.ghost,
          onPressed: onReportIssue,
        ),
      if (hasDetails)
        IcButton(
          label: 'Details',
          size: IcControlSize.sm,
          tone: IcButtonTone.ghost,
          onPressed: () => unawaited(
            showIcErrorDiagnosticsDialog(
              context,
              summary: summary,
              technicalDetails: technicalDetails,
              statusCode: statusCode,
            ),
          ),
        ),
    ];

    return IcBanner(
      title: title,
      message: summary,
      tone: IcStatusTone.fault,
      icon: 'warning',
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
Future<void> showIcErrorDiagnosticsDialog(
  BuildContext context, {
  required String summary,
  String? technicalDetails,
  int? statusCode,
  String title = 'Technical details',
}) {
  final payload = _buildDiagnosticsPayload(
    summary: summary,
    technicalDetails: technicalDetails,
    statusCode: statusCode,
  );
  return showGeneralDialog<void>(
    context: context,
    barrierDismissible: true,
    barrierLabel: 'Close technical details',
    barrierColor: const Color(0x00000000),
    transitionDuration: const Duration(milliseconds: 140),
    pageBuilder: (dialogContext, _, _) => _IcErrorDiagnosticsModal(
      title: title,
      summary: summary,
      statusCode: statusCode,
      payload: payload,
      onClose: () => Navigator.of(dialogContext).pop(),
    ),
  );
}

String _buildDiagnosticsPayload({
  required String summary,
  String? technicalDetails,
  int? statusCode,
}) {
  final buffer = StringBuffer();
  buffer.writeln('Summary: $summary');
  if (statusCode != null) {
    buffer.writeln('Status: $statusCode');
  }
  final details = technicalDetails?.trim();
  if (details != null && details.isNotEmpty) {
    buffer.writeln();
    buffer.writeln(details);
  }
  return buffer.toString().trim();
}

final class _IcErrorDiagnosticsModal extends StatefulWidget {
  const _IcErrorDiagnosticsModal({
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
  State<_IcErrorDiagnosticsModal> createState() =>
      _IcErrorDiagnosticsModalState();
}

final class _IcErrorDiagnosticsModalState
    extends State<_IcErrorDiagnosticsModal> {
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
