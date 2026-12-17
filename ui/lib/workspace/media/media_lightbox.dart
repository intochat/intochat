import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/design/app_icon/ic_app_icon.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../files/files_browser_client.dart';
import 'media_gallery_models.dart';

/// Full-bleed asset preview + provenance & metadata inspector + 1-click
/// *"Edit in PhotoCraft / VectorCraft / FilmCraft / SolidCraft"* launcher.
class MediaLightbox extends StatelessWidget {
  const MediaLightbox({
    super.key,
    required this.item,
    required this.onClose,
    required this.onEditInStudio,
    this.loading = false,
    this.canPrevious = false,
    this.canNext = false,
    this.onPrevious,
    this.onNext,
    this.onRevealInFiles,
  });

  final MediaAssetItem item;
  final VoidCallback onClose;
  final void Function(MediaAssetItem item) onEditInStudio;
  final bool loading;
  final bool canPrevious;
  final bool canNext;
  final VoidCallback? onPrevious;
  final VoidCallback? onNext;
  final ValueChanged<MediaAssetItem>? onRevealInFiles;

  IconData _previewGlyph() => switch (item.category) {
    MediaGalleryCategory.photosRaster => LucideIcons.image,
    MediaGalleryCategory.vectorsUi => LucideIcons.penTool,
    MediaGalleryCategory.videoAudio => LucideIcons.film,
    MediaGalleryCategory.threeDCad => LucideIcons.boxes,
    MediaGalleryCategory.aiSpaceMedia => LucideIcons.sparkles,
    MediaGalleryCategory.all => LucideIcons.file,
  };

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return ColoredBox(
      key: const ValueKey('media-lightbox-overlay'),
      color: c.scrim,
      child: SafeArea(
        child: Padding(
          padding: EdgeInsets.all(tokens.p16),
          child: Container(
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(tokens.panel),
              border: Border.all(color: c.borderHairline),
              boxShadow: UiShadows.xl(c),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                _buildHeader(c, tokens),
                Expanded(
                  child: LayoutBuilder(
                    builder: (context, constraints) {
                      final wide = constraints.maxWidth >= 720;
                      final stage = _buildStage(c, tokens);
                      final metaPane = _buildMetadataPane(c, tokens);
                      if (!wide) {
                        return Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Expanded(flex: 3, child: stage),
                            Expanded(flex: 2, child: metaPane),
                          ],
                        );
                      }
                      return Row(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Expanded(child: stage),
                          SizedBox(width: 300, child: metaPane),
                        ],
                      );
                    },
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildHeader(UiColors c, UiTokens tokens) {
    return Container(
      height: 54,
      padding: EdgeInsets.symmetric(horizontal: tokens.p16),
      decoration: BoxDecoration(
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          IcAppIcon(appId: item.targetStudioId, size: 28),
          SizedBox(width: tokens.p10),
          Expanded(
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  item.name,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w700,
                    color: c.textStrong,
                  ),
                ),
                Text(
                  '${item.category.label} · ${item.provenance}',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
              ],
            ),
          ),
          if (onPrevious != null)
            UiMixIconButton(
              key: const ValueKey('media-lightbox-prev'),
              icon: LucideIcons.chevronLeft,
              tooltip: 'Previous item',
              enabled: canPrevious,
              onPressed: canPrevious ? onPrevious : null,
            ),
          if (onNext != null)
            UiMixIconButton(
              key: const ValueKey('media-lightbox-next'),
              icon: LucideIcons.chevronRight,
              tooltip: 'Next item',
              enabled: canNext,
              onPressed: canNext ? onNext : null,
            ),
          SizedBox(width: tokens.p8),
          UiMixButton.preset(
            key: ValueKey('media-lightbox-edit-${item.targetStudioId}'),
            label: item.editButtonLabel,
            style: UiMixButtonStyle.primary,
            compact: true,
            allowEllipsis: false,
            iconData: LucideIcons.externalLink,
            onPressed: () => onEditInStudio(item),
          ),
          SizedBox(width: tokens.p8),
          UiMixIconButton(
            key: const ValueKey('media-lightbox-close'),
            icon: LucideIcons.x,
            tooltip: 'Close preview',
            onPressed: onClose,
          ),
        ],
      ),
    );
  }

  Widget _buildStage(UiColors c, UiTokens tokens) {
    return Container(
      color: c.surfaceSunk,
      padding: EdgeInsets.all(tokens.p20),
      alignment: Alignment.center,
      child: loading
          ? const UiLottie(
              asset: 'assets/lottie/loading_orbit.json',
              width: 48,
              height: 48,
              fallbackIcon: 'image',
            )
          : item.previewBytes != null
          ? ClipRRect(
              borderRadius: BorderRadius.circular(tokens.card),
              child: Image.memory(
                item.previewBytes!,
                key: const ValueKey('media-lightbox-image'),
                fit: BoxFit.contain,
              ),
            )
          : Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Container(
                  width: 88,
                  height: 88,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    borderRadius: BorderRadius.circular(tokens.panel),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(_previewGlyph(), size: 40, color: c.accent),
                ),
                SizedBox(height: tokens.p12),
                TagPill(label: item.formatBadge, tone: TagTone.accent),
                SizedBox(height: tokens.p8),
                Text(
                  'Ready for interactive editing in ${item.targetStudioTitle}',
                  style: UiType.textStyle(13, color: c.textMuted),
                ),
              ],
            ),
    );
  }

  Widget _buildMetadataPane(UiColors c, UiTokens tokens) {
    return Container(
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(left: BorderSide(color: c.borderHairline)),
      ),
      padding: EdgeInsets.all(tokens.p16),
      child: ListView(
        children: [
          Text(
            'PROVENANCE & DETAILS',
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w700,
              color: c.textMuted,
            ),
          ),
          SizedBox(height: tokens.p12),
          _DetailRow(label: 'Format', value: item.formatBadge),
          _DetailRow(label: 'Category', value: item.category.label),
          _DetailRow(label: 'Provenance', value: item.provenance),
          _DetailRow(label: 'Size', value: formatByteSize(item.sizeBytes)),
          _DetailRow(label: 'Path', value: item.path),
          _DetailRow(label: 'Studio', value: item.targetStudioTitle),
          if (item.dimensionsLabel != null)
            _DetailRow(label: 'Dimensions', value: item.dimensionsLabel!),
          SizedBox(height: tokens.p16),
          UiMixButton.preset(
            key: const ValueKey('media-lightbox-primary-cta'),
            label: item.editButtonLabel,
            style: UiMixButtonStyle.primary,
            iconData: LucideIcons.externalLink,
            onPressed: () => onEditInStudio(item),
          ),
          if (onRevealInFiles != null) ...[
            SizedBox(height: tokens.p8),
            UiMixButton.preset(
              key: const ValueKey('media-lightbox-reveal-files'),
              label: 'Reveal in Files',
              style: UiMixButtonStyle.secondary,
              iconData: LucideIcons.folderOpen,
              onPressed: () => onRevealInFiles!(item),
            ),
          ],
        ],
      ),
    );
  }
}

class _DetailRow extends StatelessWidget {
  const _DetailRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 82,
            child: Text(label, style: UiType.textStyle(12, color: c.textMuted)),
          ),
          Expanded(
            child: Text(
              value,
              style: UiType.tabularStyle(12, color: c.textBody),
              maxLines: 3,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
    );
  }
}
