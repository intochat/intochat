import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_content.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_cards.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/data_nodes.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

final class ChatInlineCardsList extends StatelessWidget {
  const ChatInlineCardsList({
    super.key,
    required this.cards,
    required this.hyperlinks,
    this.onOpenApp,
  });

  final List<ChatCardItem> cards;
  final List<ChatHyperlinkItem> hyperlinks;
  final ValueChanged<String>? onOpenApp;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: t.space.p8,
      children: [
        if (hyperlinks.isNotEmpty)
          Wrap(
            spacing: t.space.p8,
            runSpacing: t.space.p6,
            children: [
              for (final link in hyperlinks)
                IcHyperlinkPill(
                  semanticsId: link.key,
                  label: link.label,
                  brandAsset: link.brandAsset,
                  appIcon: link.appIcon,
                  onPressed: onOpenApp != null
                      ? () => onOpenApp!(_resolveStudioTarget(link))
                      : null,
                ),
            ],
          ),
        for (final card in cards)
          if (card.kind.toLowerCase() != 'hyperlink') _buildCard(card),
      ],
    );
  }

  String _resolveStudioTarget(ChatHyperlinkItem link) {
    final lower = '${link.label} ${link.brandAsset ?? ''}'.toLowerCase();
    if (lower.contains('.xlsx') || lower.contains('gridcraft')) {
      return 'gridcraft';
    }
    if (lower.contains('.figcraft') || lower.contains('figcraft')) {
      return 'figcraft';
    }
    return 'files';
  }

  Widget _buildCard(ChatCardItem card) {
    final kind = card.kind.toLowerCase();
    if (kind == 'chart') {
      final series = [
        for (final e in card.fields.entries)
          ChartSeriesUiModel(
            label: e.key,
            value: double.tryParse(e.value) ?? 0,
          ),
      ];
      return IcChartCard(title: card.title, chartKind: 'bar', series: series);
    }
    if (kind == 'markdraw') {
      return IcMarkdrawCard(
        diagramId: card.title,
        revision: int.tryParse(card.fields['revision'] ?? '1') ?? 1,
        svgMarkup: card.fields['svgMarkup'] ?? '',
      );
    }
    if (kind == 'voice' || kind == 'voiceclip') {
      return IcVoiceClipCard(
        durationLabel: card.fields['duration'] ?? '0:24',
        transcriptExcerpt: card.fields['transcript'],
      );
    }
    if (kind == 'approval') {
      return IcApprovalCard(
        title: card.title,
        summary: card.status,
        status: card.status.toLowerCase(),
        rows: [
          for (final e in card.fields.entries)
            IcApprovalRow(label: e.key, oldValue: '', newValue: e.value),
        ],
      );
    }
    return IcMarkdown(text: '**${card.title}** — ${card.status}');
  }
}
