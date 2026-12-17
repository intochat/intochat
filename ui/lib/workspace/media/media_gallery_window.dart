import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'media_gallery_client.dart';
import 'media_gallery_controller.dart';
import 'media_gallery_models.dart';
import 'media_gallery_tiles.dart';
import 'media_lightbox.dart';

/// Native 120fps virtualized Consumer Media & Creations Gallery (`app.media`,
/// Title: `"Gallery"`), built strictly on `UiColors` / `UiTokens` / `UiType`.
class MediaGalleryWindow extends StatefulWidget {
  const MediaGalleryWindow({
    super.key,
    this.session,
    this.client,
    this.controller,
    this.onOpenStudio,
    this.onRevealInFiles,
  }) : assert(
         session != null || client != null || controller != null,
         'Provide session, client, or controller.',
       );

  final BrainSessionController? session;
  final MediaGalleryClient? client;
  final MediaGalleryController? controller;
  final void Function(String studioId, String documentPath)? onOpenStudio;
  final ValueChanged<MediaAssetItem>? onRevealInFiles;

  @override
  State<MediaGalleryWindow> createState() => _MediaGalleryWindowState();
}

class _MediaGalleryWindowState extends State<MediaGalleryWindow> {
  late final MediaGalleryController _controller;
  late final bool _ownsController;
  final TextEditingController _searchCtrl = TextEditingController();

  @override
  void initState() {
    super.initState();
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
    } else {
      final client =
          widget.client ?? BrainMediaGalleryClient(session: widget.session);
      _controller = MediaGalleryController(client: client);
      _ownsController = true;
      unawaited(_controller.initialize());
    }
  }

  @override
  void dispose() {
    _searchCtrl.dispose();
    if (_ownsController) {
      _controller.dispose();
    }
    super.dispose();
  }

  void _launchStudio(MediaAssetItem item) {
    if (widget.onOpenStudio != null) {
      widget.onOpenStudio!(item.targetStudioId, item.path);
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: _controller,
      builder: (context, _) {
        final c = UiColors.of(context);
        final items = _controller.filteredItems;
        final lightbox = _controller.lightboxItem;
        final lightboxIdx = lightbox == null
            ? -1
            : items.indexWhere((i) => i.id == lightbox.id);

        return CallbackShortcuts(
          bindings: <ShortcutActivator, VoidCallback>{
            if (lightbox != null)
              const SingleActivator(LogicalKeyboardKey.escape):
                  _controller.closeLightbox,
            if (lightbox != null)
              const SingleActivator(LogicalKeyboardKey.arrowLeft): () =>
                  _controller.stepLightbox(-1),
            if (lightbox != null)
              const SingleActivator(LogicalKeyboardKey.arrowRight): () =>
                  _controller.stepLightbox(1),
          },
          child: Focus(
            autofocus: true,
            child: ColoredBox(
              key: const ValueKey('media-gallery-window'),
              color: c.surfacePage,
              child: Stack(
                children: [
                  Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      _buildToolbar(context, c),
                      _buildCategoryStrip(context, c),
                      Expanded(child: _buildBody(context, c, items)),
                    ],
                  ),
                  if (lightbox != null)
                    Positioned.fill(
                      child: MediaLightbox(
                        item: lightbox,
                        loading: _controller.lightboxLoading,
                        onClose: _controller.closeLightbox,
                        onEditInStudio: _launchStudio,
                        canPrevious: lightboxIdx > 0,
                        canNext:
                            lightboxIdx >= 0 && lightboxIdx < items.length - 1,
                        onPrevious: () => _controller.stepLightbox(-1),
                        onNext: () => _controller.stepLightbox(1),
                        onRevealInFiles: widget.onRevealInFiles,
                      ),
                    ),
                ],
              ),
            ),
          ),
        );
      },
    );
  }

  Widget _buildToolbar(BuildContext context, UiColors c) {
    final tokens = UiTokens.of(context);
    final total = _controller.filteredItems.length;

    return Container(
      key: const ValueKey('media-gallery-toolbar'),
      height: 54,
      padding: EdgeInsets.symmetric(horizontal: tokens.p16),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          Icon(LucideIcons.images, size: 18, color: c.accent),
          SizedBox(width: tokens.p10),
          Text(
            'Gallery',
            style: UiType.textStyle(
              15,
              weight: FontWeight.w700,
              color: c.textStrong,
            ),
          ),
          SizedBox(width: tokens.p8),
          TagPill(label: '$total', tone: TagTone.neutral),
          const Spacer(),
          SizedBox(
            width: 240,
            child: UiMixField(
              fieldKey: const ValueKey('media-gallery-search-input'),
              label: '',
              controller: _searchCtrl,
              placeholder: 'Search photos, SVGs, 3D, videos…',
              leadingIcon: 'search',
              clearable: true,
              autocorrect: false,
              onChanged: _controller.setSearchQuery,
            ),
          ),
          SizedBox(width: tokens.p8),
          UiMixIconButton(
            key: const ValueKey('media-gallery-refresh-btn'),
            icon: LucideIcons.rotateCw,
            tooltip: 'Refresh Gallery',
            onPressed: () => unawaited(_controller.refresh()),
          ),
        ],
      ),
    );
  }

  Widget _buildCategoryStrip(BuildContext context, UiColors c) {
    final tokens = UiTokens.of(context);
    return Container(
      height: 44,
      padding: EdgeInsets.symmetric(horizontal: tokens.p12),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: Row(
          children: [
            for (final cat in MediaGalleryCategory.values)
              Padding(
                padding: const EdgeInsets.only(right: 6),
                child: MediaCategoryFilterChip(
                  key: ValueKey('media-filter-${cat.name}'),
                  label: cat.label,
                  count: _controller.countForCategory(cat),
                  selected: _controller.activeCategory == cat,
                  onTap: () => _controller.setCategory(cat),
                ),
              ),
          ],
        ),
      ),
    );
  }

  Widget _buildBody(
    BuildContext context,
    UiColors c,
    List<MediaAssetItem> items,
  ) {
    final tokens = UiTokens.of(context);
    if (_controller.loading && _controller.allItems.isEmpty) {
      return const Center(
        child: UiLottie(
          asset: 'assets/lottie/loading_orbit.json',
          width: 48,
          height: 48,
          fallbackIcon: 'image',
        ),
      );
    }

    if (_controller.error != null) {
      return Center(
        child: Padding(
          padding: EdgeInsets.all(tokens.p24),
          child: UiErrorBoundaryCard(
            title: 'Could not load Gallery',
            message: _controller.error!,
            onRetry: () => unawaited(_controller.refresh()),
          ),
        ),
      );
    }

    if (items.isEmpty) {
      return Center(
        key: const ValueKey('media-gallery-empty'),
        child: Padding(
          padding: EdgeInsets.all(tokens.p24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.images, size: 36, color: c.textMuted),
              SizedBox(height: tokens.p12),
              Text(
                'No matching creations',
                style: UiType.textStyle(
                  15,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              SizedBox(height: tokens.p4),
              Text(
                'Try another category filter or create assets in ArtCraft studios.',
                style: UiType.textStyle(13, color: c.textMuted),
              ),
            ],
          ),
        ),
      );
    }

    return LayoutBuilder(
      builder: (context, constraints) {
        final cols = (constraints.maxWidth / 220).floor().clamp(1, 6);
        return CustomScrollView(
          key: const ValueKey('media-gallery-grid'),
          slivers: [
            SliverPadding(
              padding: EdgeInsets.all(tokens.p16),
              sliver: SliverGrid.builder(
                gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
                  crossAxisCount: cols,
                  mainAxisSpacing: 12,
                  crossAxisSpacing: 12,
                  childAspectRatio: 0.92,
                ),
                itemCount: items.length,
                itemBuilder: (context, index) {
                  final item = items[index];
                  return MediaGalleryGridTile(
                    key: ValueKey('media-card-${item.id}'),
                    item: item,
                    selected: _controller.selectedId == item.id,
                    onTap: () => unawaited(_controller.openLightbox(item)),
                    onEdit: () => _launchStudio(item),
                  );
                },
              ),
            ),
          ],
        );
      },
    );
  }
}
