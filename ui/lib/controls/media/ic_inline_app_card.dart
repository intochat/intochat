import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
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
    this.height = 400,
    this.interactiveByDefault = true,
    this.onExpand,
    this.onPopOut,
  });

  final String appId, title, kind;
  final String? documentPath;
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
    return Container(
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
            height: 38,
            padding: EdgeInsets.symmetric(horizontal: t.space.p10),
            decoration: BoxDecoration(
              color: t.colors.recessed,
              borderRadius: BorderRadius.vertical(
                top: Radius.circular(t.radii.card),
              ),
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
                if (widget.onExpand != null)
                  IcButton(
                    label: 'Expand',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: widget.onExpand,
                  ),
                if (widget.onPopOut != null)
                  IcButton(
                    label: 'Pop Out',
                    size: IcControlSize.sm,
                    tone: IcButtonTone.ghost,
                    onPressed: widget.onPopOut,
                  ),
              ],
            ),
          ),
          Padding(
            padding: EdgeInsets.all(t.space.p16),
            child: _live
                ? Text(
                    'Embedded ${widget.appId}${widget.documentPath != null ? ' · ${widget.documentPath}' : ''}',
                    style: t.type.body,
                  )
                : Row(
                    mainAxisAlignment: MainAxisAlignment.spaceBetween,
                    children: [
                      Text(
                        '${widget.appId} preview (auto-hibernated)',
                        style: t.type.caption.copyWith(
                          color: t.colors.inkMuted,
                        ),
                      ),
                      IcButton(
                        label: 'Interact Live',
                        size: IcControlSize.sm,
                        tone: IcButtonTone.primary,
                        onPressed: () => setState(() => _live = true),
                      ),
                    ],
                  ),
          ),
        ],
      ),
    );
  }
}
