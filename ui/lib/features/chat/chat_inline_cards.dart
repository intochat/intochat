import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';

final class ChatInlineCardsList extends StatelessWidget {
  const ChatInlineCardsList({
    super.key,
    required this.cards,
    required this.hyperlinks,
    this.blocks = const [],
    this.onOpenApp,
  });

  final List<ChatCardItem> cards;
  final List<ChatHyperlinkItem> hyperlinks;
  final List<ChatContentBlock> blocks;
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
        for (final block in blocks) _buildBlock(block),
      ],
    );
  }

  Widget _buildBlock(ChatContentBlock block) {
    final kind = block.kind.toLowerCase();
    if (kind == 'image' || kind == 'image_gallery') {
      return IcImageGalleryCard(
        title: block.title,
        images: [
          if (block.uri != null && block.uri!.isNotEmpty)
            IcImageGalleryItem(
              uri: block.uri!,
              caption: block.title,
              mediaType: block.mediaType,
            ),
        ],
      );
    }
    if (kind == 'audio') {
      return IcVoiceClipCard(
        durationLabel: block.durationLabel ?? '0:00',
        transcriptExcerpt: block.title,
      );
    }
    if (kind == 'video') {
      return IcVideoCard(
        src: block.uri ?? '',
        title: block.title,
        durationLabel: block.durationLabel,
      );
    }
    if (kind == 'embedded_app') {
      final appId = block.appId ?? 'files';
      final target =
          block.documentPath != null && block.documentPath!.isNotEmpty
          ? '$appId?doc=${Uri.encodeComponent(block.documentPath!)}'
          : appId;
      return IcInlineAppCard(
        appId: appId,
        title: block.title ?? appId,
        documentPath: block.documentPath,
        onPopOut: onOpenApp != null ? () => onOpenApp!(target) : null,
      );
    }
    return const SizedBox.shrink();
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
