import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_web_viewport.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcInlineAppCard extends StatefulWidget {
  const IcInlineAppCard({
    super.key,
    required this.appId,
    required this.title,
    this.kind = 'artcraft',
    this.documentPath,
    this.embedUrl,
    this.subtitle,
    this.child,
    this.height = 400,
    this.interactiveByDefault = true,
    this.onExpand,
    this.onPopOut,
  });

  final String appId, title, kind;
  final String? documentPath, embedUrl, subtitle;
  final Widget? child;
  final double height;
  final bool interactiveByDefault;
  final VoidCallback? onExpand;
  final VoidCallback? onPopOut;

  @override
  State<IcInlineAppCard> createState() => _IcInlineAppCardState();
}

final class _IcInlineAppCardState extends State<IcInlineAppCard> {
  late bool _live = widget.interactiveByDefault;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final hasEmbed = widget.embedUrl != null && widget.embedUrl!.isNotEmpty;
    return Container(
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 40,
            padding: EdgeInsets.symmetric(horizontal: t.space.p10),
            decoration: BoxDecoration(
              color: t.colors.recessed,
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              spacing: t.space.p8,
              children: [
                IcIcon(name: 'app-window', size: 14, color: t.colors.accent),
                Expanded(
                  child: Text(
                    widget.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.captionStrong,
                  ),
                ),
                IcBadge(
                  label: _live ? 'Live' : 'Hibernated',
                  tone: _live ? IcStatusTone.done : IcStatusTone.neutral,
                ),
                IcButton(
                  label: _live ? 'Hibernate' : 'Interact Live',
                  size: IcControlSize.sm,
                  tone: _live ? IcButtonTone.ghost : IcButtonTone.primary,
                  onPressed: () => setState(() => _live = !_live),
                ),
                if (widget.onExpand != null)
                  IcButton(
                    label: 'Expand',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: widget.onExpand,
                  ),
                if (widget.onPopOut != null)
                  IcButton(
                    label: kIsWeb ? 'Pop Out' : 'Open Window',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: widget.onPopOut,
                  ),
              ],
            ),
          ),
          if (_live && hasEmbed)
            SizedBox(
              height: widget.height,
              child: IcWebViewport(
                title: widget.title,
                url: widget.embedUrl,
                onPopOut: widget.onPopOut,
              ),
            )
          else if (_live && widget.child != null)
            widget.child!
          else
            Padding(
              padding: EdgeInsets.all(t.space.p16),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Expanded(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.start,
                      spacing: 2,
                      children: [
                        Text(
                          _live
                              ? '${widget.appId}${widget.documentPath != null ? ' · ${widget.documentPath}' : ''}'
                              : '${widget.appId} preview (hibernated)',
                          style: t.type.bodyStrong,
                        ),
                        if (widget.subtitle != null &&
                            widget.subtitle!.isNotEmpty)
                          Text(
                            widget.subtitle!,
                            style: t.type.caption.copyWith(
                              color: t.colors.inkMuted,
                            ),
                          ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}
