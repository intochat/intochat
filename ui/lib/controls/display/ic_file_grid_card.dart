import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Clean FigCraft Page 14 Thumbnail Grid card for files and folders.
final class IcFileGridCard extends StatefulWidget {
  const IcFileGridCard({
    super.key,
    required this.name,
    this.isFolder = false,
    this.iconAsset,
    this.isAppTile = false,
    this.sourceBadge,
    this.metaLabel,
    this.selected = false,
    this.onSelect,
    this.onMenu,
  });

  final String name;
  final bool isFolder;
  final String? iconAsset;
  final bool isAppTile;
  final String? sourceBadge;
  final String? metaLabel;
  final bool selected;
  final VoidCallback? onSelect;
  final VoidCallback? onMenu;

  @override
  State<IcFileGridCard> createState() => _IcFileGridCardState();
}

final class _IcFileGridCardState extends State<IcFileGridCard> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final bg = widget.selected
        ? t.colors.accent.withValues(alpha: 0.12)
        : _hovered
        ? t.colors.surfaceSubtle
        : t.colors.surface;
    final border = widget.selected ? t.colors.accent : t.colors.border;

    return MouseRegion(
      cursor: widget.onSelect != null
          ? SystemMouseCursors.click
          : SystemMouseCursors.basic,
      onEnter: (_) => setState(() => _hovered = true),
      onExit: (_) => setState(() => _hovered = false),
      child: GestureDetector(
        onTap: widget.onSelect,
        behavior: HitTestBehavior.opaque,
        child: Container(
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: bg,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(
              color: border,
              width: widget.selected ? 1.5 : 1,
            ),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: 12,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                spacing: 10,
                children: [
                  if (widget.isFolder)
                    SizedBox(
                      width: 34,
                      height: 34,
                      child: Center(
                        child: IcIcon(
                          name: 'folder',
                          size: 24,
                          color: t.colors.accent,
                        ),
                      ),
                    )
                  else if (widget.iconAsset != null &&
                      widget.iconAsset!.isNotEmpty)
                    IcBrandIcon(
                      assetId: widget.iconAsset!,
                      size: 34,
                      isAppTile: widget.isAppTile,
                    )
                  else
                    IcIcon(name: 'file', size: 24, color: t.colors.inkMuted),
                  Expanded(
                    child: Text(
                      widget.name,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.bodyStrong,
                    ),
                  ),
                  if (widget.onMenu != null)
                    IcIconButton(
                      icon: 'ellipsis-vertical',
                      tooltip: 'Actions for ${widget.name}',
                      size: 28,
                      onPressed: widget.onMenu,
                    ),
                ],
              ),
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                crossAxisAlignment: CrossAxisAlignment.center,
                spacing: 8,
                children: [
                  if (widget.sourceBadge != null &&
                      widget.sourceBadge!.isNotEmpty)
                    Flexible(
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 3,
                        ),
                        decoration: BoxDecoration(
                          color: t.colors.recessed,
                          borderRadius: BorderRadius.circular(999),
                        ),
                        child: Text(
                          widget.sourceBadge!,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.caption.copyWith(fontSize: 11),
                        ),
                      ),
                    )
                  else
                    const SizedBox.shrink(),
                  if (widget.metaLabel != null && widget.metaLabel!.isNotEmpty)
                    Text(
                      widget.metaLabel!,
                      style: t.type.caption.copyWith(
                        fontFeatures: const [FontFeature.tabularFigures()],
                      ),
                    ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
