import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_local_image.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_media_scope.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcImageGalleryItem {
  const IcImageGalleryItem({required this.uri, this.caption, this.mediaType});

  final String uri;
  final String? caption, mediaType;
}

final class IcImageGalleryCard extends StatelessWidget {
  const IcImageGalleryCard({
    super.key,
    required this.images,
    this.title,
    this.onOpenLightbox,
  });

  final List<IcImageGalleryItem> images;
  final String? title;
  final ValueChanged<IcImageGalleryItem>? onOpenLightbox;

  void _openLightbox(BuildContext context, IcImageGalleryItem img) {
    if (onOpenLightbox != null) {
      onOpenLightbox!(img);
      return;
    }
    final overlay = Overlay.maybeOf(context);
    if (overlay == null) return;
    late OverlayEntry entry;
    entry = OverlayEntry(
      builder: (ctx) =>
          _IcLightboxOverlay(item: img, onClose: () => entry.remove()),
    );
    overlay.insert(entry);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final media = IcMediaScope.maybeOf(context);
    final headers = media?.headers();
    if (images.isEmpty) return const SizedBox.shrink();
    return Container(
      padding: EdgeInsets.all(t.space.p8),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          if (title != null && title!.isNotEmpty)
            Padding(
              padding: EdgeInsets.symmetric(horizontal: t.space.p4),
              child: Text(title!, style: t.type.captionStrong),
            ),
          Wrap(
            spacing: t.space.p8,
            runSpacing: t.space.p8,
            children: [
              for (final img in images.take(4))
                NakedButton(
                  onPressed: () => _openLightbox(context, img),
                  semanticLabel: img.caption ?? img.uri,
                  builder: (_, state, _) {
                    final w = images.length == 1 ? 320.0 : 156.0;
                    final h = images.length == 1 ? 200.0 : 120.0;
                    return Container(
                      width: w,
                      height: h,
                      clipBehavior: Clip.antiAlias,
                      decoration: BoxDecoration(
                        color: t.colors.surface,
                        borderRadius: BorderRadius.circular(t.radii.button),
                        border: Border.all(
                          color: state.isHovered
                              ? t.colors.accent
                              : t.colors.border,
                        ),
                      ),
                      child: Stack(
                        fit: StackFit.expand,
                        children: [
                          buildIcUriImage(
                                media?.resolveUri(img.uri) ?? img.uri,
                                fit: BoxFit.cover,
                                headers: headers,
                                errorBuilder: (_, _, _) =>
                                    _fallbackTile(t, img.caption ?? img.uri),
                              ) ??
                              _fallbackTile(t, img.caption ?? img.uri),
                          if (img.caption != null && img.caption!.isNotEmpty)
                            Positioned(
                              left: 6,
                              right: 6,
                              bottom: 6,
                              child: Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 8,
                                  vertical: 3,
                                ),
                                decoration: BoxDecoration(
                                  color: t.colors.scrim,
                                  borderRadius: BorderRadius.circular(
                                    t.radii.sm,
                                  ),
                                ),
                                child: Text(
                                  img.caption!,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: t.type.caption.copyWith(
                                    color: t.colors.contrastWell,
                                  ),
                                ),
                              ),
                            ),
                        ],
                      ),
                    );
                  },
                ),
            ],
          ),
        ],
      ),
    );
  }

  Widget _fallbackTile(IcThemeData t, String label) => Padding(
    padding: EdgeInsets.all(t.space.p8),
    child: Column(
      mainAxisAlignment: MainAxisAlignment.center,
      spacing: t.space.p6,
      children: [
        IcIcon(name: 'image', size: 24, color: t.colors.accent),
        Text(
          label,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: t.type.caption,
        ),
      ],
    ),
  );
}

final class _IcLightboxOverlay extends StatelessWidget {
  const _IcLightboxOverlay({required this.item, required this.onClose});

  final IcImageGalleryItem item;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final media = IcMediaScope.maybeOf(context);
    final headers = media?.headers();
    final resolvedUri = media?.resolveUri(item.uri) ?? item.uri;
    return GestureDetector(
      onTap: onClose,
      child: Container(
        color: t.colors.scrim,
        padding: EdgeInsets.all(t.space.p24),
        child: Center(
          child: GestureDetector(
            onTap: () {},
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 820, maxHeight: 620),
              child: Container(
                padding: EdgeInsets.all(t.space.p16),
                decoration: BoxDecoration(
                  color: t.colors.surface,
                  borderRadius: BorderRadius.circular(t.radii.card),
                  border: Border.all(color: t.colors.border),
                  boxShadow: t.elevation.xl,
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: t.space.p12,
                  children: [
                    Row(
                      spacing: t.space.p8,
                      children: [
                        Expanded(
                          child: Text(
                            item.caption ?? item.uri,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: t.type.bodyStrong,
                          ),
                        ),
                        IcButton(
                          label: 'Copy URI',
                          icon: 'copy',
                          size: IcControlSize.sm,
                          tone: IcButtonTone.secondary,
                          onPressed: () => unawaited(
                            Clipboard.setData(ClipboardData(text: item.uri)),
                          ),
                        ),
                        IcIconButton(
                          icon: 'x',
                          tooltip: 'Close',
                          size: 26,
                          onPressed: onClose,
                        ),
                      ],
                    ),
                    Flexible(
                      child: InteractiveViewer(
                        minScale: 0.5,
                        maxScale: 4.0,
                        child:
                            buildIcUriImage(
                              resolvedUri,
                              fit: BoxFit.contain,
                              headers: headers,
                              errorBuilder: (_, _, _) => Center(
                                child: Text(item.uri, style: t.type.caption),
                              ),
                            ) ??
                            Center(
                              child: Text(item.uri, style: t.type.caption),
                            ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
