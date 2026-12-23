import 'package:flutter/widgets.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/components/code/code_feature_block.dart';
import '../../src/primitives/text/ui_markdown.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'artcraft_file_routing.dart';
import 'files_browser_client.dart';

bool isQuickViewMarkdownFile(String name) {
  final lower = name.toLowerCase();
  return lower.endsWith('.md') || lower.endsWith('.markdown');
}

bool isQuickViewCodeFile(String name) {
  final ext = name.contains('.') ? name.split('.').last.toLowerCase() : '';
  return const {
    'feature',
    'cs',
    'csx',
    'dart',
    'json',
    'ts',
    'tsx',
    'js',
    'jsx',
    'py',
    'yaml',
    'yml',
    'sh',
    'bash',
    'ps1',
    'sql',
    'xml',
    'html',
    'css',
  }.contains(ext);
}

String quickViewCodeLanguageFor(String name) {
  final ext = name.contains('.') ? name.split('.').last.toLowerCase() : '';
  return switch (ext) {
    'feature' => 'gherkin',
    'cs' || 'csx' => 'csharp',
    'dart' => 'dart',
    'json' => 'json',
    'ts' || 'tsx' => 'typescript',
    'js' || 'jsx' => 'javascript',
    'py' => 'python',
    'yaml' || 'yml' => 'yaml',
    'sh' || 'bash' || 'ps1' => 'shell',
    'sql' => 'sql',
    'xml' || 'html' || 'svg' => 'xml',
    _ => 'text',
  };
}

class QuickViewReadOnlyTextSurface extends StatelessWidget {
  const QuickViewReadOnlyTextSurface({
    super.key,
    required this.fileName,
    required this.text,
  });

  final String fileName;
  final String text;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    if (isQuickViewMarkdownFile(fileName)) {
      return Container(
        padding: const EdgeInsets.all(16),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(color: c.borderHairline),
          boxShadow: UiShadows.md(c),
        ),
        child: UiMarkdown(
          text,
          style: UiType.textStyle(13.5, color: c.textBody, height: 1.55),
        ),
      );
    }
    if (isQuickViewCodeFile(fileName)) {
      return UiCodeFeatureBlock(
        title: fileName,
        language: quickViewCodeLanguageFor(fileName),
        code: text,
        maxHeight: 340,
      );
    }
    return DecoratedBox(
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
        boxShadow: UiShadows.md(c),
      ),
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Text(
          text,
          style: UiType.textStyle(13, color: c.textBody, height: 1.5),
        ),
      ),
    );
  }
}

class QuickViewMetadataAndActions extends StatelessWidget {
  const QuickViewMetadataAndActions({
    super.key,
    required this.item,
    this.studioRoute,
    this.onAskIno,
    this.onDownload,
    this.onOpenStudio,
  });

  final FileItemDto item;
  final ArtCraftStudioRoute? studioRoute;
  final ValueChanged<FileItemDto>? onAskIno;
  final ValueChanged<FileItemDto>? onDownload;
  final void Function(String studioId, String documentPath)? onOpenStudio;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final route = studioRoute;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              QuickViewMetaRow(label: 'Type', value: item.typeLabel),
              QuickViewMetaRow(
                label: 'Size',
                value: formatByteSize(item.sizeBytes),
              ),
              if (item.displayPath != null)
                QuickViewMetaRow(label: 'Path', value: item.displayPath!),
            ],
          ),
        ),
        const SizedBox(height: 12),
        if (route != null && onOpenStudio != null) ...[
          UiMixButton.preset(
            key: ValueKey('files-edit-in-${route.studioId}'),
            label: 'Edit in ${route.studioTitle}',
            iconData: LucideIcons.externalLink,
            style: UiMixButtonStyle.primary,
            compact: true,
            allowEllipsis: false,
            onPressed: () => onOpenStudio!(
              route.studioId,
              ArtCraftFileRouting.documentPathOf(item),
            ),
          ),
          const SizedBox(height: 8),
        ],
        UiOverflowSafeActionRow(
          maxVisible: 2,
          actions: [
            if (onAskIno != null)
              UiMixButton.preset(
                label: 'Ask Ino',
                iconData: LucideIcons.sparkles,
                style: route == null
                    ? UiMixButtonStyle.primary
                    : UiMixButtonStyle.secondary,
                compact: true,
                allowEllipsis: false,
                onPressed: () => onAskIno!(item),
              ),
            if (onDownload != null && item.contentUrl != null)
              UiMixButton.preset(
                label: 'Download',
                iconData: LucideIcons.download,
                style: UiMixButtonStyle.secondary,
                compact: true,
                allowEllipsis: false,
                onPressed: () => onDownload!(item),
              ),
            UiMixButton.preset(
              label: 'Copy Path',
              iconData: LucideIcons.link,
              style: UiMixButtonStyle.secondary,
              compact: true,
              allowEllipsis: false,
              onPressed: () => Clipboard.setData(
                ClipboardData(text: item.displayPath ?? item.name),
              ),
            ),
            UiMixButton.preset(
              label: 'Copy URI',
              iconData: LucideIcons.cpu,
              style: UiMixButtonStyle.secondary,
              compact: true,
              allowEllipsis: false,
              onPressed: () => Clipboard.setData(
                ClipboardData(text: item.resolvedNeuronUri),
              ),
            ),
          ],
        ),
      ],
    );
  }
}

class QuickViewMetaRow extends StatelessWidget {
  const QuickViewMetaRow({super.key, required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 3),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 56,
            child: Text(label, style: UiType.textStyle(12, color: c.textMuted)),
          ),
          Expanded(
            child: Text(
              value,
              style: UiType.textStyle(12, color: c.textBody, tnum: true),
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
    );
  }
}
