import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/design/app_icon/ic_app_icon.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../files/files_browser_client.dart';
import 'media_gallery_models.dart';

/// Category filter pill inside [MediaGalleryWindow].
class MediaCategoryFilterChip extends StatelessWidget {
  const MediaCategoryFilterChip({
    super.key,
    required this.label,
    required this.count,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final int count;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      onTap: onTap,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
          decoration: BoxDecoration(
            color: selected ? c.accentTint : c.surfaceSunk,
            borderRadius: BorderRadius.circular(tokens.pill),
            border: Border.all(color: selected ? c.accent : c.borderHairline),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                label,
                style: UiType.textStyle(
                  12,
                  weight: selected ? FontWeight.w600 : FontWeight.w500,
                  color: selected ? c.textStrong : c.textMuted,
                ),
              ),
              const SizedBox(width: 6),
              Text(
                '$count',
                style: UiType.tabularStyle(
                  11.5,
                  color: selected ? c.accent : c.textSubtle,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// Individual virtualized grid card inside [MediaGalleryWindow].
class MediaGalleryGridTile extends StatelessWidget {
  const MediaGalleryGridTile({
    super.key,
    required this.item,
    required this.selected,
    required this.onTap,
    required this.onEdit,
  });

  final MediaAssetItem item;
  final bool selected;
  final VoidCallback onTap;
  final VoidCallback onEdit;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      onTap: onTap,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(
              color: selected ? c.accent : c.borderHairline,
              width: selected ? 1.5 : 1,
            ),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(
                child: Container(
                  decoration: BoxDecoration(
                    color: c.surfaceSunk,
                    borderRadius: BorderRadius.vertical(
                      top: Radius.circular(tokens.card - 1),
                    ),
                  ),
                  alignment: Alignment.center,
                  child: item.previewBytes != null
                      ? ClipRRect(
                          borderRadius: BorderRadius.vertical(
                            top: Radius.circular(tokens.card - 1),
                          ),
                          child: Image.memory(
                            item.previewBytes!,
                            fit: BoxFit.cover,
                            width: double.infinity,
                            height: double.infinity,
                          ),
                        )
                      : IcAppIcon(appId: item.targetStudioId, size: 42),
                ),
              ),
              Padding(
                padding: EdgeInsets.all(tokens.p10),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      item.name,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    const SizedBox(height: 3),
                    Row(
                      children: [
                        Expanded(
                          child: Text(
                            '${item.formatBadge} · ${formatByteSize(item.sizeBytes)}',
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.tabularStyle(
                              11.5,
                              color: c.textMuted,
                            ),
                          ),
                        ),
                        GestureDetector(
                          key: ValueKey('media-card-edit-${item.id}'),
                          onTap: onEdit,
                          child: Icon(
                            LucideIcons.externalLink,
                            size: 14,
                            color: c.accent,
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
