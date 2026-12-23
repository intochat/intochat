import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'package:intochat_os_flutter_shell/src/nodes/cards/approval_card.dart';
import 'package:intochat_os_flutter_shell/src/nodes/cards/record_card.dart';
import 'package:intochat_os_flutter_shell/src/primitives/primitives.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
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
