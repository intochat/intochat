import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Crisp 44px single-line Mac Finder / FigCraft Page 14 file or folder row.
final class IcFileEntryRow extends StatefulWidget {
  const IcFileEntryRow({
    super.key,
    required this.name,
    this.isFolder = false,
    this.iconAsset,
    this.isAppTile = false,
    this.sourceBadge,
    this.sizeLabel,
    this.modifiedLabel,
    this.actionLabel,
    this.selected = false,
    this.onSelect,
    this.onAction,
    this.onMenu,
  });

  final String name;
  final bool isFolder;
  final String? iconAsset;
  final bool isAppTile;
  final String? sourceBadge;
  final String? sizeLabel;
  final String? modifiedLabel;
  final String? actionLabel;
  final bool selected;
  final VoidCallback? onSelect;
  final VoidCallback? onAction;
  final VoidCallback? onMenu;

  @override
  State<IcFileEntryRow> createState() => _IcFileEntryRowState();
}

final class _IcFileEntryRowState extends State<IcFileEntryRow> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final bg = widget.selected
        ? t.colors.accent.withValues(alpha: 0.14)
        : _hovered
        ? t.colors.surfaceSubtle
        : t.colors.surface;
    final border = widget.selected
        ? t.colors.accent.withValues(alpha: 0.55)
        : t.colors.border;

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
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 12),
          decoration: BoxDecoration(
            color: bg,
            borderRadius: BorderRadius.circular(t.radii.button),
            border: Border.all(color: border),
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            spacing: 10,
            children: [
              if (widget.isFolder)
                SizedBox(
                  width: 24,
                  height: 24,
                  child: Center(
                    child: IcIcon(
                      name: 'folder',
                      size: 18,
                      color: t.colors.accent,
                    ),
                  ),
                )
              else if (widget.iconAsset != null && widget.iconAsset!.isNotEmpty)
                IcBrandIcon(
                  assetId: widget.iconAsset!,
                  size: 24,
                  isAppTile: widget.isAppTile,
                )
              else
                IcIcon(name: 'file', size: 18, color: t.colors.inkMuted),
              Expanded(
                child: Text(
                  widget.name,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: widget.selected ? t.type.bodyStrong : t.type.body,
                ),
              ),
              if (widget.sourceBadge != null && widget.sourceBadge!.isNotEmpty)
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 140),
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: t.colors.recessed,
                      borderRadius: BorderRadius.circular(t.radii.pill),
                    ),
                    child: Text(
                      widget.sourceBadge!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption.copyWith(fontSize: 11),
                    ),
                  ),
                ),
              if (widget.sizeLabel != null && widget.sizeLabel!.isNotEmpty)
                SizedBox(
                  width: 68,
                  child: Text(
                    widget.sizeLabel!,
                    textAlign: TextAlign.right,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption.copyWith(
                      fontFeatures: const [FontFeature.tabularFigures()],
                    ),
                  ),
                ),
              if (widget.modifiedLabel != null &&
                  widget.modifiedLabel!.isNotEmpty)
                SizedBox(
                  width: 110,
                  child: Text(
                    widget.modifiedLabel!,
                    textAlign: TextAlign.right,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption.copyWith(
                      fontFeatures: const [FontFeature.tabularFigures()],
                    ),
                  ),
                ),
              if (widget.isFolder)
                IcIcon(
                  name: 'chevron-right',
                  size: 15,
                  color: t.colors.inkMuted,
                )
              else if (widget.actionLabel != null &&
                  widget.actionLabel!.isNotEmpty &&
                  widget.onAction != null)
                IcButton(
                  label: widget.actionLabel!,
                  icon: 'external-link',
                  tone: IcButtonTone.secondary,
                  size: IcControlSize.sm,
                  onPressed: widget.onAction,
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
        ),
      ),
    );
  }
}
