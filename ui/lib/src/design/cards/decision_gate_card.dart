import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/display_primitives.dart';
import '../../theme/ui_colors.dart';
import '../../theme/ui_theme.dart';
import '../../theme/ui_tokens.dart';
import '../keys.dart';
import 'card_shell.dart';

/// Lifecycle state of a Decision Gate card.
enum DecisionGateState { pending, applying, approved, rejected, error }

/// Kind of gate waiting for human approval in the coding workspace.
enum DecisionGateKind {
  planRatification('PlanRatification', 'Plan Ratification'),
  prApproval('PrApproval', 'Pull Request Approval');

  const DecisionGateKind(this.wireName, this.label);
  final String wireName;
  final String label;

  static DecisionGateKind fromWire(String raw) => switch (raw) {
    'PrApproval' => DecisionGateKind.prApproval,
    _ => DecisionGateKind.planRatification,
  };
}

/// One change row summarized inside a [DecisionGateCard].
@immutable
class DecisionGateChange {
  const DecisionGateChange({
    required this.label,
    required this.detail,
    required this.delta,
    this.tone = TagTone.neutral,
  });

  factory DecisionGateChange.fromJson(Map<String, Object?> json) =>
      DecisionGateChange(
        label: json['label'] as String,
        detail: json['detail'] as String,
        delta: json['delta'] as String,
        tone:
            TagTone.values.asNameMap()[json['tone'] as String?] ??
            TagTone.neutral,
      );

  final String label;
  final String detail;
  final String delta;
  final TagTone tone;

  Map<String, Object?> toJson() => {
    'label': label,
    'detail': detail,
    'delta': delta,
    'tone': tone.name,
  };
}

/// Wire-aligned payload for a docked Decision Gate / ChangeCard.
@immutable
class DecisionGateData {
  const DecisionGateData({
    required this.gateId,
    required this.kind,
    required this.title,
    required this.summary,
    required this.changes,
    this.approveLabel = 'Ratify Plan',
    this.approveDetail = 'Lock slices and continue execution',
    this.rejectLabel = 'Revise Slices',
    this.rejectDetail = 'Return to planning without applying changes',
    this.decidedBy = 'Owner',
    this.decidedAt = '14:48',
    this.resultDetail,
    this.errorText,
  });

  factory DecisionGateData.fromJson(Map<String, Object?> json) =>
      DecisionGateData(
        gateId: json['gateId'] as String,
        kind: DecisionGateKind.fromWire(
          json['kind'] as String? ?? 'PlanRatification',
        ),
        title: json['title'] as String,
        summary: json['summary'] as String,
        changes: (json['changes'] as List? ?? const [])
            .cast<Map<String, Object?>>()
            .map(DecisionGateChange.fromJson)
            .toList(growable: false),
        approveLabel: json['approveLabel'] as String? ?? 'Ratify Plan',
        approveDetail:
            json['approveDetail'] as String? ??
            'Lock slices and continue execution',
        rejectLabel: json['rejectLabel'] as String? ?? 'Revise Slices',
        rejectDetail:
            json['rejectDetail'] as String? ??
            'Return to planning without applying changes',
        decidedBy: json['decidedBy'] as String? ?? 'Owner',
        decidedAt: json['decidedAt'] as String? ?? '14:48',
        resultDetail: json['resultDetail'] as String?,
        errorText: json['errorText'] as String?,
      );

  final String gateId;
  final DecisionGateKind kind;
  final String title;
  final String summary;
  final List<DecisionGateChange> changes;
  final String approveLabel;
  final String approveDetail;
  final String rejectLabel;
  final String rejectDetail;
  final String decidedBy;
  final String decidedAt;
  final String? resultDetail;
  final String? errorText;

  Map<String, Object?> toJson() => {
    'gateId': gateId,
    'kind': kind.wireName,
    'title': title,
    'summary': summary,
    'changes': [for (final ch in changes) ch.toJson()],
    'approveLabel': approveLabel,
    'approveDetail': approveDetail,
    'rejectLabel': rejectLabel,
    'rejectDetail': rejectDetail,
    'decidedBy': decidedBy,
    'decidedAt': decidedAt,
    'resultDetail': resultDetail,
    'errorText': errorText,
  };
}

/// Central keyboard shortcut dispatcher for [DecisionGateCard] (`⌥A` Approve /
/// Retry, `⌥R` Reject, `⌥C` Chat with Ino, `Esc` Dismiss).
///
/// Shared by [DecisionGateCard] itself and host workspaces so shortcuts are
/// defined in one place and never double-fire.
KeyEventResult handleDecisionGateKeyEvent(
  KeyEvent event, {
  required DecisionGateState state,
  bool handleEscape = true,
  VoidCallback? onApprove,
  VoidCallback? onReject,
  VoidCallback? onChat,
  VoidCallback? onDismiss,
  VoidCallback? onRetry,
}) {
  if (event is! KeyDownEvent) return KeyEventResult.ignored;
  if (state != DecisionGateState.pending && state != DecisionGateState.error) {
    return KeyEventResult.ignored;
  }
  final kb = HardwareKeyboard.instance;
  final key = event.logicalKey;

  if (kb.isAltPressed && !kb.isControlPressed && !kb.isMetaPressed) {
    if (key == LogicalKeyboardKey.keyA) {
      final action = state == DecisionGateState.error ? onRetry : onApprove;
      if (action == null) return KeyEventResult.ignored;
      action();
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.keyR) {
      if (onReject == null) return KeyEventResult.ignored;
      onReject();
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.keyC) {
      if (onChat == null) return KeyEventResult.ignored;
      onChat();
      return KeyEventResult.handled;
    }
  }
  if (handleEscape && key == LogicalKeyboardKey.escape) {
    final action = onDismiss ?? onChat;
    if (action == null) return KeyEventResult.ignored;
    action();
    return KeyEventResult.handled;
  }
  return KeyEventResult.ignored;
}

/// Keyboard-first docked Decision Gate / ChangeCard.
///
/// Renders numbered actions (`1` Approve / Ratify Plan, `2` Revise Slices /
/// Reject, `3` Chat about this) and handles `⌥A` (Approve), `⌥R` (Reject),
/// `⌥C` (Chat with Ino), and `Esc` (Dismiss), with full [UiColors.ring] focus
/// styling.
class DecisionGateCard extends StatelessWidget {
  const DecisionGateCard({
    super.key,
    required this.source,
    required this.data,
    required this.state,
    this.onApprove,
    this.onReject,
    this.onChat,
    this.onDismiss,
    this.onRetry,
    this.focusNode,
    this.autofocus = false,
    this.compact = false,
    this.width = 760,
  });

  final CardSource source;
  final DecisionGateData data;
  final DecisionGateState state;
  final VoidCallback? onApprove;
  final VoidCallback? onReject;
  final VoidCallback? onChat;
  final VoidCallback? onDismiss;
  final VoidCallback? onRetry;
  final FocusNode? focusNode;
  final bool autofocus;
  final bool compact;
  final double width;

  KeyEventResult _handleKey(BuildContext context, KeyEvent event) {
    final chatAction = onChat ?? PromptScope.maybeOf(context)?.onChat;
    return handleDecisionGateKeyEvent(
      event,
      state: state,
      onApprove: onApprove,
      onReject: onReject,
      onChat: chatAction,
      onDismiss: onDismiss,
      onRetry: onRetry,
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final d = data;

    switch (state) {
      case DecisionGateState.approved:
        return CardResult(
          source: source,
          width: width,
          tone: ResultTone.done,
          text: '${d.approveLabel} confirmed by ${d.decidedBy}, ${d.decidedAt}',
          detail: d.resultDetail ?? d.title,
          expanded: _changesTable(c, tokens, d),
        );
      case DecisionGateState.rejected:
        return CardResult(
          source: source,
          width: width,
          tone: ResultTone.rejected,
          text: '${d.rejectLabel} requested by ${d.decidedBy}, ${d.decidedAt}',
          detail: d.resultDetail ?? 'Nothing merged',
          expanded: _changesTable(c, tokens, d),
        );
      case DecisionGateState.pending:
      case DecisionGateState.applying:
      case DecisionGateState.error:
        final applying = state == DecisionGateState.applying;
        final error = state == DecisionGateState.error;
        final scope = PromptScope.maybeOf(context);
        final effectiveChat = onChat ?? scope?.onChat;
        final hasAncestorKeys = PromptKeys.maybeOf(context) != null;

        final card = CardShell(
          source: source,
          width: width,
          status: switch (state) {
            DecisionGateState.applying => CardChip(
              label: 'Applying',
              fg: c.working,
              bg: c.workingBg,
              icon: const WorkingSpinner(size: 12),
            ),
            DecisionGateState.error => CardChip(
              label: 'Not applied',
              fg: c.error,
              bg: c.errorBg,
              icon: Icon(LucideIcons.triangleAlert, size: 13, color: c.error),
            ),
            _ => CardChip(
              label: 'Needs your approval',
              fg: c.accent,
              bg: c.accentTint,
              icon: Icon(LucideIcons.hand, size: 13, color: c.accent),
            ),
          },
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(
                children: [
                  Text(
                    d.kind.label.toUpperCase(),
                    style: UiType.textStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.textMuted,
                    ).copyWith(letterSpacing: 0.6),
                  ),
                  const SizedBox(width: 8),
                  TagPill(label: d.gateId, tone: TagTone.neutral),
                ],
              ),
              const SizedBox(height: 4),
              Text(
                d.title,
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  15,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                  height: 1.4,
                ),
              ),
              const SizedBox(height: 2),
              Text(
                d.summary,
                style: UiType.textStyle(13, color: c.textMuted, height: 1.45),
              ),
              if (d.changes.isNotEmpty) ...[
                const SizedBox(height: 12),
                _changesTable(c, tokens, d),
              ],
              if (error) ...[
                const SizedBox(height: 12),
                CardError(
                  text:
                      d.errorText ??
                      'Gate check failed before applying. Nothing changed.',
                  onRetry: onRetry,
                ),
              ],
              const SizedBox(height: 12),
              if (applying)
                const CardWorking(
                  text: 'Recording decision and dispatching worktree runners…',
                )
              else
                PromptOptions(
                  options: [
                    if (error)
                      PromptOption(
                        'Try again',
                        icon: LucideIcons.rotateCcw,
                        detail: 'Re-run gate checks before applying',
                        onTap: onRetry,
                      )
                    else
                      PromptOption(
                        d.approveLabel,
                        icon: LucideIcons.circleCheck,
                        detail: d.approveDetail,
                        onTap: onApprove,
                      ),
                    PromptOption(
                      d.rejectLabel,
                      icon: LucideIcons.rotateCcw,
                      detail: d.rejectDetail,
                      danger: d.kind == DecisionGateKind.prApproval,
                      onTap: onReject,
                    ),
                  ],
                  note:
                      '${d.changes.length} ${d.changes.length == 1 ? 'item' : 'items'} in scope',
                ),
              if (!applying) ...[
                const SizedBox(height: 10),
                _ShortcutStrip(
                  approveLabel: error ? 'Retry' : 'Approve',
                  rejectLabel: 'Reject',
                  onApprove: error ? onRetry : onApprove,
                  onReject: onReject,
                  onChat: effectiveChat,
                  onDismiss: onDismiss ?? effectiveChat,
                ),
              ],
            ],
          ),
        );

        final withScope = onChat != null && scope?.onChat != onChat
            ? PromptScope(
                docked: scope?.docked ?? false,
                onChat: onChat,
                child: card,
              )
            : card;

        final withKeys = (!hasAncestorKeys || focusNode != null)
            ? PromptKeys(
                focusNode: focusNode,
                autofocus: autofocus,
                onEscape: onDismiss,
                child: withScope,
              )
            : withScope;

        return Focus(
          canRequestFocus: false,
          skipTraversal: true,
          onKeyEvent: (_, event) => _handleKey(context, event),
          child: withKeys,
        );
    }
  }

  Widget _changesTable(UiColors c, UiTokens tokens, DecisionGateData d) {
    final visible = compact ? d.changes.take(3).toList() : d.changes;
    return Container(
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(tokens.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        children: [
          for (final (i, ch) in visible.indexed)
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
              decoration: BoxDecoration(
                color: i.isOdd ? c.surfaceSunk.withValues(alpha: 0.45) : null,
                border: i == 0
                    ? null
                    : Border(top: BorderSide(color: c.borderHairline)),
              ),
              child: Row(
                children: [
                  Expanded(
                    flex: 4,
                    child: Text(
                      ch.label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    flex: 5,
                    child: Text(
                      ch.detail,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  ),
                  const SizedBox(width: 10),
                  TagPill(label: ch.delta, tone: ch.tone),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _ShortcutStrip extends StatelessWidget {
  const _ShortcutStrip({
    required this.approveLabel,
    required this.rejectLabel,
    this.onApprove,
    this.onReject,
    this.onChat,
    this.onDismiss,
  });

  final String approveLabel;
  final String rejectLabel;
  final VoidCallback? onApprove;
  final VoidCallback? onReject;
  final VoidCallback? onChat;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.only(top: 8),
      decoration: BoxDecoration(
        border: Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: Wrap(
        spacing: 12,
        runSpacing: 6,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          _ShortcutChip(keys: '⌥A', label: approveLabel, onTap: onApprove),
          _ShortcutChip(keys: '⌥R', label: rejectLabel, onTap: onReject),
          _ShortcutChip(keys: '⌥C', label: 'Chat with Ino', onTap: onChat),
          _ShortcutChip(keys: 'Esc', label: 'Dismiss', onTap: onDismiss),
        ],
      ),
    );
  }
}

class _ShortcutChip extends StatelessWidget {
  const _ShortcutChip({required this.keys, required this.label, this.onTap});

  final String keys;
  final String label;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return MouseRegion(
      cursor: onTap != null ? SystemMouseCursors.click : MouseCursor.defer,
      child: GestureDetector(
        onTap: onTap,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              constraints: const BoxConstraints(minWidth: 22),
              height: 22,
              padding: const EdgeInsets.symmetric(horizontal: 6),
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(tokens.xs),
                border: Border.all(color: c.borderHairline),
              ),
              child: Text(
                keys,
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: c.textBody,
                  tnum: true,
                ),
              ),
            ),
            const SizedBox(width: 5),
            Text(label, style: UiType.textStyle(12, color: c.textMuted)),
          ],
        ),
      ),
    );
  }
}
