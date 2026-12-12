import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../primitives/actions/button.dart';
import '../primitives/actions/icon_button.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_shadows.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_tokens.dart';
import 'friendly_error_formatter.dart';

/// Bounded, overflow-proof Warm Ink & Paper error banner (`DESIGN.md §14.7`).
///
/// Always clamps height to [maxHeight] (default `96px`) and truncates copy to
/// [maxLines] (default `3`), so even multi-kilobyte server faults never push a
/// header `Column` into a `RenderFlex` overflow. Raw technical details open on
/// demand inside a scrollable diagnostics dialog.
class FriendlyErrorBanner extends StatelessWidget {
  const FriendlyErrorBanner({
    super.key,
    required this.error,
    this.onRetry,
    this.onDismiss,
    this.margin = const EdgeInsets.fromLTRB(14, 8, 14, 4),
    this.maxHeight = 96,
    this.maxLines = 3,
    this.detailsTitle = 'Error details',
  });

  final FriendlyError error;
  final VoidCallback? onRetry;
  final VoidCallback? onDismiss;
  final EdgeInsetsGeometry margin;
  final double maxHeight;
  final int maxLines;
  final String detailsTitle;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final hasDetails =
        error.technicalDetails != null &&
        error.technicalDetails!.trim().isNotEmpty;

    return Padding(
      padding: margin,
      child: ConstrainedBox(
        constraints: BoxConstraints(maxHeight: maxHeight),
        child: Container(
          padding: const EdgeInsets.fromLTRB(12, 8, 8, 8),
          decoration: BoxDecoration(
            color: c.errorBg,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.error.withValues(alpha: 0.35)),
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            children: [
              Icon(LucideIcons.triangleAlert, size: 16, color: c.error),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  error.summary,
                  maxLines: maxLines,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w500,
                    color: c.textStrong,
                    height: 1.35,
                  ),
                ),
              ),
              if (onRetry != null && error.retryable) ...[
                const SizedBox(width: 8),
                UiMixButton.preset(
                  key: const ValueKey('friendly-error-retry'),
                  label: 'Try again',
                  style: UiMixButtonStyle.secondary,
                  compact: true,
                  onPressed: onRetry,
                ),
              ],
              if (hasDetails) ...[
                const SizedBox(width: 6),
                UiMixButton.preset(
                  key: const ValueKey('friendly-error-details'),
                  label: 'Details',
                  style: UiMixButtonStyle.ghost,
                  compact: true,
                  onPressed: () => unawaited(
                    showErrorDiagnosticsDialog(
                      context,
                      title: detailsTitle,
                      error: error,
                    ),
                  ),
                ),
              ],
              if (onDismiss != null) ...[
                const SizedBox(width: 4),
                UiMixIconButton(
                  key: const ValueKey('friendly-error-dismiss'),
                  icon: LucideIcons.x,
                  tooltip: 'Dismiss',
                  size: 14,
                  onPressed: onDismiss,
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

/// Scrollable Warm Ink & Paper modal (`DESIGN.md §10.10`) displaying technical
/// diagnostics with a one-click Copy action.
Future<void> showErrorDiagnosticsDialog(
  BuildContext context, {
  required String title,
  required FriendlyError error,
}) => showNakedDialog<void>(
  context: context,
  barrierColor: Colors.black.withValues(alpha: 0.36),
  builder: (_) => _ErrorDiagnosticsDialog(title: title, error: error),
);

class _ErrorDiagnosticsDialog extends StatefulWidget {
  const _ErrorDiagnosticsDialog({required this.title, required this.error});

  final String title;
  final FriendlyError error;

  @override
  State<_ErrorDiagnosticsDialog> createState() =>
      _ErrorDiagnosticsDialogState();
}

class _ErrorDiagnosticsDialogState extends State<_ErrorDiagnosticsDialog> {
  bool _copied = false;

  Future<void> _copy() async {
    final payload = widget.error.technicalDetails ?? widget.error.summary;
    await Clipboard.setData(ClipboardData(text: payload));
    if (!mounted) return;
    setState(() => _copied = true);
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted) setState(() => _copied = false);
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final details = widget.error.technicalDetails ?? widget.error.summary;

    return Center(
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Material(
          color: Colors.transparent,
          child: Container(
            key: const ValueKey('error-diagnostics-dialog'),
            constraints: const BoxConstraints(maxWidth: 520, maxHeight: 520),
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.panel),
              border: Border.all(color: c.borderHairline),
              boxShadow: UiShadows.xl(c),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    Icon(LucideIcons.triangleAlert, size: 18, color: c.error),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Text(
                        widget.title,
                        style: UiType.displayStyle(
                          20,
                          weight: FontWeight.w700,
                          color: c.textStrong,
                        ),
                      ),
                    ),
                    UiMixIconButton(
                      icon: LucideIcons.x,
                      tooltip: 'Close',
                      onPressed: () => Navigator.of(context).pop(),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                Text(
                  widget.error.summary,
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w500,
                    color: c.textBody,
                    height: 1.45,
                  ),
                ),
                const SizedBox(height: 12),
                Flexible(
                  child: Container(
                    width: double.infinity,
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(tokens.button),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: SingleChildScrollView(
                      child: SelectableText(
                        details,
                        style: UiType.tabularStyle(
                          12,
                          color: c.textMuted,
                          height: 1.45,
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 16),
                Row(
                  mainAxisAlignment: MainAxisAlignment.end,
                  children: [
                    UiMixButton.preset(
                      key: const ValueKey('error-diagnostics-copy'),
                      label: _copied ? 'Copied' : 'Copy diagnostics',
                      iconData: _copied ? LucideIcons.check : LucideIcons.copy,
                      style: UiMixButtonStyle.secondary,
                      compact: true,
                      onPressed: () => unawaited(_copy()),
                    ),
                    const SizedBox(width: 8),
                    UiMixButton.preset(
                      key: const ValueKey('error-diagnostics-close'),
                      label: 'Close',
                      style: UiMixButtonStyle.primary,
                      compact: true,
                      onPressed: () => Navigator.of(context).pop(),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
