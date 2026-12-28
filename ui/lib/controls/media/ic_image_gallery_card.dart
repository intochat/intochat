import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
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

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (images.isEmpty) return const SizedBox.shrink();
    return Container(
      padding: EdgeInsets.all(t.space.p8),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Wrap(
        spacing: t.space.p8,
        runSpacing: t.space.p8,
        children: [
          for (final img in images.take(4))
            NakedButton(
              onPressed: onOpenLightbox != null
                  ? () => onOpenLightbox!(img)
                  : null,
              builder: (_, _, _) => Container(
                width: images.length == 1 ? 320 : 156,
                height: images.length == 1 ? 200 : 120,
                padding: EdgeInsets.all(t.space.p8),
                decoration: BoxDecoration(
                  color: t.colors.surface,
                  borderRadius: BorderRadius.circular(t.radii.button),
                  border: Border.all(color: t.colors.border),
                ),
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.center,
                  spacing: t.space.p6,
                  children: [
                    IcIcon(name: 'image', size: 24, color: t.colors.accent),
                    Text(
                      img.caption ?? img.uri,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption,
                    ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
