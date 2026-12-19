import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../core/friendly_error_banner.dart';
import '../../core/friendly_error_formatter.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../actions/button.dart';

/// Recoverable error boundary card (`FigCraft` `Feedback/ErrorBoundaryCard`,
/// `DESIGN.md` §14.7 & §16) showing a plain-English summary, optional
/// scrollable technical diagnostics modal, and optional Retry CTA.
final class UiErrorBoundaryCard extends StatelessWidget {
  const UiErrorBoundaryCard({
    super.key,
    required this.title,
    required this.message,
    this.detail,
    this.retryLabel = 'Retry',
    this.onRetry,
    this.retryControl,
    this.automationName,
  });

  final String title;
  final String message;
  final String? detail;
  final String retryLabel;
  final VoidCallback? onRetry;
  final Widget? retryControl;
  final String? automationName;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final cleanDetail = detail?.trim();
    final hasDetail = cleanDetail != null && cleanDetail.isNotEmpty;
    final cleanTitle = title.trim().isEmpty ? 'Something went wrong' : title;
    final cleanMessage = message.trim();
    final semantics = (automationName ?? '').trim().isNotEmpty
        ? automationName!.trim()
        : cleanTitle;

    return Semantics(
      container: true,
      label: semantics,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 680),
        child: Container(
          padding: const EdgeInsets.fromLTRB(14, 12, 12, 12),
          decoration: BoxDecoration(
            color: c.errorBg,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.error.withValues(alpha: 0.35)),
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Padding(
                padding: const EdgeInsets.only(top: 2),
                child: Icon(
                  LucideIcons.triangleAlert,
                  size: 16,
                  color: c.error,
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      cleanTitle,
                      style: UiType.textStyle(
                        14,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                        height: 1.35,
                      ),
                    ),
                    if (cleanMessage.isNotEmpty) ...[
                      const SizedBox(height: 2),
                      Text(
                        cleanMessage,
                        style: UiType.textStyle(
                          13,
                          color: c.textBody,
                          height: 1.4,
                        ),
                      ),
                    ],
                  ],
                ),
              ),
              if (hasDetail || retryControl != null || onRetry != null) ...[
                const SizedBox(width: 10),
                Wrap(
                  spacing: 6,
                  runSpacing: 6,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    if (hasDetail)
                      UiMixButton.preset(
                        label: 'Details',
                        style: UiMixButtonStyle.ghost,
                        compact: true,
                        allowEllipsis: false,
                        onPressed: () => unawaited(
                          showErrorDiagnosticsDialog(
                            context,
                            title: cleanTitle,
                            error: FriendlyError(
                              summary: cleanMessage.isEmpty
                                  ? cleanTitle
                                  : cleanMessage,
                              technicalDetails: cleanDetail,
                            ),
                          ),
                        ),
                      ),
                    if (retryControl != null)
                      retryControl!
                    else if (onRetry != null)
                      UiMixButton.preset(
                        label: retryLabel.trim().isEmpty ? 'Retry' : retryLabel,
                        style: UiMixButtonStyle.secondary,
                        compact: true,
                        allowEllipsis: false,
                        onPressed: onRetry,
                      ),
                  ],
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
