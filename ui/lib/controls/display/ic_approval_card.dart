import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcApprovalRow {
  const IcApprovalRow({
    required this.label,
    required this.oldValue,
    required this.newValue,
    this.amount,
    this.warn = false,
  });

  final String label;
  final String oldValue;
  final String newValue;
  final String? amount;
  final bool warn;
}

/// Permission / ConsentSheet approval card (UI Kit V8 Page 08).
final class IcApprovalCard extends StatelessWidget {
  const IcApprovalCard({
    super.key,
    required this.title,
    required this.summary,
    required this.rows,
    required this.status,
    this.icon,
    this.onApprove,
    this.onReject,
    this.scopeLabel,
    this.rejectLabel = 'Deny',
    this.approveLabel = 'Approve',
  });

  final String title;
  final String summary;
  final List<IcApprovalRow> rows;
  final String status;
  final String? icon;
  final VoidCallback? onApprove;
  final VoidCallback? onReject;
  final String? scopeLabel;
  final String rejectLabel;
  final String approveLabel;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final lower = status.toLowerCase();
    final isPending = lower == 'pending';
    final tone = switch (lower) {
      'approved' => IcStatusTone.done,
      'rejected' || 'denied' || 'error' => IcStatusTone.fault,
      _ => IcStatusTone.thinking,
    };

    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(
          color: isPending ? t.colors.accent : t.colors.border,
        ),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              if (icon != null && icon!.isNotEmpty)
                IcIcon(name: icon!, size: 16, color: t.colors.accent),
              Expanded(child: Text(title, style: t.type.bodyStrong)),
              if (scopeLabel != null && scopeLabel!.isNotEmpty)
                IcBadge(label: scopeLabel!, tone: IcStatusTone.accent)
              else
                IcStatusPill(label: status, tone: tone),
            ],
          ),
          if (summary.isNotEmpty) Text(summary, style: t.type.caption),
          for (final row in rows)
            Row(
              spacing: t.space.p8,
              children: [
                Text(row.label, style: t.type.caption),
                Expanded(
                  child: Text(
                    row.oldValue.isEmpty
                        ? row.newValue
                        : '${row.oldValue} → ${row.newValue}',
                    style: t.type.codeInline.copyWith(
                      color: row.warn ? t.colors.fault : t.colors.ink,
                    ),
                  ),
                ),
                if (row.amount != null && row.amount!.isNotEmpty)
                  Text(
                    row.amount!,
                    style: t.type.captionStrong.copyWith(
                      color: row.warn ? t.colors.fault : t.colors.ink,
                      fontFeatures: const [FontFeature.tabularFigures()],
                    ),
                  ),
              ],
            ),
          if (isPending && (onApprove != null || onReject != null))
            Row(
              mainAxisAlignment: MainAxisAlignment.end,
              spacing: t.space.p8,
              children: [
                if (onReject != null)
                  IcButton(
                    label: rejectLabel,
                    tone: IcButtonTone.secondary,
                    size: IcControlSize.sm,
                    onPressed: onReject,
                  ),
                if (onApprove != null)
                  IcButton(
                    label: approveLabel,
                    tone: IcButtonTone.primary,
                    size: IcControlSize.sm,
                    onPressed: onApprove,
                  ),
              ],
            ),
        ],
      ),
    );
  }
}
