
import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../design/cards/approval_card.dart';
import '../../design/cards/choice_card.dart';
import '../../design/cards/draft_card.dart';
import '../../design/cards/job_card.dart';
import '../../design/cards/record_card.dart';
import '../../design/cards/secret_card.dart';
import '../../primitives/primitives.dart';
import '../../theme/mix/ui_theme.dart';
import '../actions/button_nodes.dart';
import '../core/node_common.dart';
import '../core/wire_widget_mappers.dart';
import '../node_context.dart';

Widget renderApprovalCard(ApprovalCardNode node, NodeContext ctx) {
  final resolve = node.resolve;
  final canResolve = resolve != null && ctx.confirmation && ctx.interactive;
  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: controlNameOf(node.automationName, node.title, node.key),
    child: ApprovalCard(
      key: ValueKey('approval:${node.id}'),
      source: cardSource(
        node.systemName,
        iconKey: node.icon,
        capabilityLabel: node.capabilityLabel,
        approvalFallbackShield: true,
      ),
      readOnly: !canResolve,
      data: ApprovalData(
        title: node.title,
        summary: node.summary,
        rows: [
          for (final row in node.rows)
            ApprovalRow(
              label: row.label,
              oldValue: row.oldValue,
              newValue: row.newValue,
              amount: row.amount,
              warn: row.warn,
            ),
        ],
        valueLabel: node.valueLabel,
        systemName: node.systemName,
      ),
      state: parseApprovalState(node.status),
      onApprove: canResolve
          ? () => ctx.resolve(resolve.planId, approve: true)
          : null,
      onReject: canResolve
          ? () => ctx.resolve(resolve.planId, approve: false)
          : null,
    ),
  );
}

// --- src/nodes/choice_card.dart ---

Widget renderChoiceCard(ChoiceCardNode node, NodeContext ctx) => ChoiceCard(
  source: cardSource('Ino'),
  question: node.question,
  options: [
    for (final option in node.options)
      ChoiceOption(option.title, detail: option.detail),
  ],
  picked: node.pickedIndex,
  onPick: ctx.interactive && node.pickedIndex == null
      ? (i) {
          final pick = node.options.elementAtOrNull(i)?.pick;
          if (pick != null && pick.enabled) {
            pressCommand(pick.key, pick.command, ctx, null);
          }
        }
      : null,
);

// --- src/nodes/draft_card.dart ---

Widget renderDraftCard(DraftCardNode node, NodeContext ctx) => DraftCard(
  key: ValueKey('draft:${node.id}'),
  source: cardSource(node.channel),
  data: DraftData(
    channel: parseDraftChannel(node.channel),
    to: node.to,
    body: node.body,
    from: node.from,
    subject: node.subject,
  ),
  state: parseDraftState(node.status),
  onSend: pressOf(node.send, ctx),
  onDiscard: pressOf(node.discard, ctx),
);

// --- src/nodes/record_card.dart ---

Widget renderRecordCard(RecordCardNode node, NodeContext ctx) => RecordCard(
  source: cardSource(node.objectLabel),
  data: RecordData(
    objectLabel: node.objectLabel,
    name: node.name,
    subtitle: node.subtitle,
    linkLabel: node.linkLabel,
    fields: [
      for (final field in node.fields)
        RecordField(field.label, field.value, warn: field.warn),
    ],
  ),
  onOpen: pressOf(node.open, ctx),
);

// --- src/nodes/secret_card.dart ---

Widget renderSecretCard(SecretCardNode node, NodeContext ctx) => SecretCard(
  source: cardSource(node.savedIn),
  data: SecretRequestData(
    name: node.name,
    why: node.why,
    savedIn: node.savedIn,
  ),
  state: parseSecretState(node.status),
  onEnter: pressOf(node.enter, ctx),
  onSkip: pressOf(node.skip, ctx),
);

// --- src/nodes/job_card.dart ---

Widget renderJobCard(JobCardNode node, NodeContext ctx) => JobCard(
  source: cardSource('Job'),
  data: JobData(
    title: node.title,
    progress: node.progress > 1 ? node.progress / 100 : node.progress,
    resultText: node.resultText,
    steps: [
      for (final step in node.steps)
        JobStep(
          step.label,
          detail: step.detail,
          status: parseJobStepStatus(step.status),
        ),
    ],
  ),
  state: parseJobState(node.status),
  onCancel: pressOf(node.cancel, ctx),
  onOpenArtifact: pressOf(node.openArtifact, ctx),
  openArtifactLabel: node.openArtifact?.label ?? 'Open artifact',
);

// --- src/nodes/stat_card.dart ---
Widget renderStatCard(StatCardNode node, NodeContext ctx) => Semantics(
  container: true,
  explicitChildNodes: true,
  label: controlNameOf(node.automationName, node.label, node.key),
  child: Builder(
    builder: (context) {
      final text = Theme.of(context).textTheme;
      return UiMixSurface(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 4,
          children: [
            Text(node.label, style: text.bodySmall),
            Text(
              node.value,
              style: UiType.displayStyle(
                28,
                weight: FontWeight.w800,
                color: text.headlineSmall?.color,
              ).copyWith(fontFeatures: UiType.tabular),
            ),
            if (node.delta case final delta?)
              UiBadge.fromWire(
                label: delta,
                tone: switch (node.tone) {
                  BadgeTone.accent => UiBadgeTone.accent,
                  BadgeTone.done => UiBadgeTone.success,
                  BadgeTone.working => UiBadgeTone.warning,
                  BadgeTone.error => UiBadgeTone.danger,
                  BadgeTone.neutral => UiBadgeTone.neutral,
                },
              ),
          ],
        ),
      );
    },
  ),
);

