import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_local_image.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_media_scope.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcVideoCard extends StatelessWidget {
  const IcVideoCard({
    super.key,
    required this.src,
    this.title,
    this.posterUri,
    this.durationLabel,
    this.onOpenInFilmCraft,
  });

  final String src;
  final String? title, posterUri, durationLabel;
  final VoidCallback? onOpenInFilmCraft;

  void _handlePlay(BuildContext context) {
    if (onOpenInFilmCraft != null) {
      onOpenInFilmCraft!();
      return;
    }
    final overlay = Overlay.maybeOf(context);
    if (overlay == null) return;
    late OverlayEntry entry;
    entry = OverlayEntry(
      builder: (_) => _IcVideoPreviewOverlay(
        src: src,
        title: title,
        posterUri: posterUri,
        durationLabel: durationLabel,
        onClose: () => entry.remove(),
      ),
    );
    overlay.insert(entry);
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final media = IcMediaScope.maybeOf(context);
    final poster = buildIcUriImage(
      posterUri != null ? (media?.resolveUri(posterUri!) ?? posterUri) : null,
      fit: BoxFit.cover,
      headers: media?.headers(),
      errorBuilder: (_, _, _) => _posterFallback(t),
    );
    return Container(
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          SizedBox(
            height: 160,
            child: Stack(
              fit: StackFit.expand,
              children: [
                poster ?? _posterFallback(t),
                Center(
                  child: NakedButton(
                    onPressed: () => _handlePlay(context),
                    semanticLabel: 'Play ${title ?? src}',
                    builder: (_, state, _) => AnimatedScale(
                      scale: state.isPressed
                          ? 0.94
                          : state.isHovered
                          ? 1.06
                          : 1.0,
                      duration: t.motion.micro,
                      child: Container(
                        width: 44,
                        height: 44,
                        alignment: Alignment.center,
                        decoration: BoxDecoration(
                          color: state.isHovered
                              ? t.colors.accent
                              : t.colors.scrim,
                          shape: BoxShape.circle,
                          border: Border.all(color: t.colors.borderSpecular),
                        ),
                        child: IcIcon(
                          name: 'play',
                          size: 18,
                          color: t.colors.contrastWell,
                        ),
                      ),
                    ),
                  ),
                ),
                if (durationLabel != null && durationLabel!.isNotEmpty)
                  Positioned(
                    right: 10,
                    bottom: 10,
                    child: IcBadge(
                      label: durationLabel!,
                      tone: IcStatusTone.neutral,
                    ),
                  ),
              ],
            ),
          ),
          Padding(
            padding: EdgeInsets.all(t.space.p12),
            child: Row(
              spacing: t.space.p10,
              children: [
                IcIcon(name: 'video', size: 18, color: t.colors.accent),
                Expanded(
                  child: Text(
                    title ?? src,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.bodyStrong,
                  ),
                ),
                if (onOpenInFilmCraft != null)
                  IcButton(
                    label: 'Open in FilmCraft',
                    icon: 'external-link',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.secondary,
                    onPressed: onOpenInFilmCraft,
                  ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _posterFallback(IcThemeData t) => Container(
    color: t.colors.surface,
    alignment: Alignment.center,
    child: IcIcon(name: 'film', size: 32, color: t.colors.inkSubtle),
  );
}

final class _IcVideoPreviewOverlay extends StatelessWidget {
  const _IcVideoPreviewOverlay({
    required this.src,
    required this.onClose,
    this.title,
    this.posterUri,
    this.durationLabel,
  });

  final String src;
  final String? title, posterUri, durationLabel;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final media = IcMediaScope.maybeOf(context);
    final poster = buildIcUriImage(
      posterUri != null ? (media?.resolveUri(posterUri!) ?? posterUri) : null,
      fit: BoxFit.contain,
      headers: media?.headers(),
      errorBuilder: (_, _, _) => const SizedBox.shrink(),
    );
    return GestureDetector(
      onTap: onClose,
      child: Container(
        color: t.colors.scrim,
        padding: EdgeInsets.all(t.space.p24),
        child: Center(
          child: GestureDetector(
            onTap: () {},
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 680, maxHeight: 520),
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
                        IcIcon(name: 'video', size: 16, color: t.colors.accent),
                        Expanded(
                          child: Text(
                            title ?? src,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: t.type.bodyStrong,
                          ),
                        ),
                        if (durationLabel != null && durationLabel!.isNotEmpty)
                          IcBadge(
                            label: durationLabel!,
                            tone: IcStatusTone.neutral,
                          ),
                        IcButton(
                          label: 'Copy URI',
                          icon: 'copy',
                          size: IcControlSize.sm,
                          tone: IcButtonTone.secondary,
                          onPressed: () => unawaited(
                            Clipboard.setData(ClipboardData(text: src)),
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
                    if (poster != null)
                      Flexible(child: poster)
                    else
                      Container(
                        height: 200,
                        alignment: Alignment.center,
                        decoration: BoxDecoration(
                          color: t.colors.recessed,
                          borderRadius: BorderRadius.circular(t.radii.button),
                        ),
                        child: Text(src, style: t.type.caption),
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
