import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import 'package:intochat_os_flutter_shell/src/core/ui_text_helpers.dart';
import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/prompt_keys.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

import 'card_shell.dart';

part 'approval_card_rows.dart';

enum ApprovalState { pending, saving, approved, rejected, error }

class ApprovalRow {
  ApprovalRow({
    required this.label,
    required this.oldValue,
    required this.newValue,
    this.amount,
    this.warn = false,
  });

  final String label;
  final String? amount;
  final String oldValue;
  String newValue;
  bool edited = false;

  final bool warn;
}

class ApprovalData {
  ApprovalData({
    required this.title,
    required this.summary,
    required this.rows,
    required this.valueLabel,
    this.systemName = 'Salesforce',
    this.labelHeader = 'Record',
    this.amountHeader = 'Amount',
    this.decidedBy = 'Jeff',
    this.decidedAt = '14:32',
    this.errorText,
    this.resultText,
  });

  final String title;
  final String summary;
  final List<ApprovalRow> rows;
  final String labelHeader;
  final String amountHeader;

  final String valueLabel;

  final String systemName;
  String decidedBy;
  String decidedAt;
  String? errorText;

  String? resultText;

  int get editedCount => rows.where((r) => r.edited).length;
}

class ApprovalCard extends StatefulWidget {
  const ApprovalCard({
    super.key,
    required this.source,
    required this.data,
    required this.state,
    this.onApprove,
    this.onReject,
    this.onRetry,
    this.onEdited,
    this.onEditRow,
    this.visibleRows = 5,
    this.readOnly = false,
  });

  final CardSource source;
  final ApprovalData data;
  final ApprovalState state;
  final VoidCallback? onApprove;
  final VoidCallback? onReject;
  final VoidCallback? onRetry;
  final VoidCallback? onEdited;
  final void Function(int index, String newValue)? onEditRow;
  final int visibleRows;
  final bool readOnly;

  @override
  State<ApprovalCard> createState() => _ApprovalCardState();
}

class _ApprovalCardState extends State<ApprovalCard> {
  bool _all = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final d = widget.data;
    switch (widget.state) {
      case ApprovalState.approved:
        return CardResult(
          source: widget.source,
          tone: ResultTone.done,
          text: 'Approved by ${d.decidedBy}, ${d.decidedAt}',
          detail: d.resultText,
          expanded: _body(c, readOnly: true),
        );
      case ApprovalState.rejected:
        return CardResult(
          source: widget.source,
          tone: ResultTone.rejected,
          text: 'Rejected by ${d.decidedBy}, ${d.decidedAt}',
          detail: 'Nothing was changed',
          expanded: _body(c, readOnly: true),
        );
      default:
        return _body(
          c,
          readOnly: widget.readOnly || widget.state == ApprovalState.saving,
        );
    }
  }

  Widget _body(UiColors c, {required bool readOnly}) {
    final d = widget.data;
    final rows = _all ? d.rows : d.rows.take(widget.visibleRows).toList();
    final hidden = d.rows.length - rows.length;
    final pending = widget.state == ApprovalState.pending;
    final canAct =
        !readOnly && (widget.onApprove != null || widget.onReject != null);
    return CardShell(
      source: widget.source,
      status: pending
          ? CardChip(
              label: canAct ? 'Needs your approval' : 'Pending approval',
              fg: c.accent,
              bg: c.accentTint,
              icon: Icon(LucideIcons.hand, size: 13, color: c.accent),
            )
          : null,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            d.title,
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
              height: 1.4,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            d.summary,
            style: UiType.textStyle(13, color: c.textMuted, height: 1.45),
          ),
          const SizedBox(height: 14),
          Container(
            decoration: BoxDecoration(
              border: Border.all(color: c.borderHairline),
              borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            ),
            child: Column(
              children: [
                _HeaderRow(d: d),
                for (final (idx, r) in rows.indexed)
                  _Row(
                    row: r,
                    readOnly: readOnly || !pending,
                    onEdited: () {
                      setState(() {});
                      widget.onEdited?.call();
                      widget.onEditRow?.call(idx, r.newValue);
                    },
                  ),
                if (hidden > 0)
                  Stop(
                    onActivate: () => setState(() => _all = true),
                    builder: (context, v) => GestureDetector(
                      onTap: () => setState(() => _all = true),
                      child: MouseRegion(
                        cursor: SystemMouseCursors.click,
                        child: Container(
                          height: 36,
                          alignment: Alignment.center,
                          decoration: BoxDecoration(
                            color: v.selected ? c.accentTint : null,
                            border: Border(
                              top: BorderSide(color: c.borderHairline),
                            ),
                          ),
                          child: Text(
                            'Show all ${d.rows.length}',
                            style: UiType.textStyle(
                              13,
                              weight: FontWeight.w600,
                              color: c.accent,
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
              ],
            ),
          ),
          if (widget.state == ApprovalState.saving) ...[
            const SizedBox(height: 14),
            CardWorking(text: 'Saving to ${d.systemName}…'),
          ] else if (widget.state == ApprovalState.error) ...[
            const SizedBox(height: 14),
            if (d.errorText != null) ...[
              CardError(text: d.errorText!),
              const SizedBox(height: 10),
            ],
            if (!readOnly &&
                (widget.onRetry != null || widget.onReject != null))
              PromptOptions(
                options: [
                  PromptOption(
                    'Try again',
                    icon: LucideIcons.rotateCcw,
                    onTap: widget.onRetry,
                  ),
                  PromptOption(
                    'Reject',
                    detail: 'Nothing is changed',
                    onTap: widget.onReject,
                  ),
                ],
              ),
          ] else if (pending && canAct) ...[
            const SizedBox(height: 14),
            PromptOptions(
              options: [
                PromptOption(
                  d.rows.length == 1
                      ? 'Approve'
                      : 'Approve ${d.rows.length} changes',
                  detail: 'Saves to ${d.systemName}',
                  onTap: widget.onApprove,
                ),
                PromptOption(
                  'Reject',
                  detail: 'Nothing is changed',
                  onTap: widget.onReject,
                ),
              ],
              note: d.editedCount > 0
                  ? 'You changed ${d.editedCount} ${d.editedCount == 1 ? 'value' : 'values'}.'
                  : 'To change a ${lowercaseText(d.valueLabel)}, select it and press ↵, or click it.',
            ),
          ],
        ],
      ),
    );
  }
}
