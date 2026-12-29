import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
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

  static bool _isNetworkUri(String? uri) =>
      uri != null && (uri.startsWith('http://') || uri.startsWith('https://'));

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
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
                if (_isNetworkUri(posterUri))
                  Image.network(
                    posterUri!,
                    fit: BoxFit.cover,
                    errorBuilder: (_, _, _) => _posterFallback(t),
                  )
                else
                  _posterFallback(t),
                Center(
                  child: Container(
                    width: 44,
                    height: 44,
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: t.colors.scrim,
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
