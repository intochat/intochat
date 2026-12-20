part of 'app_catalog_launcher.dart';

class _AllAppsLauncherCard extends StatefulWidget {
  const _AllAppsLauncherCard({
    super.key,
    required this.spec,
    required this.onTap,
  });

  final SmartAppTileSpec spec;
  final VoidCallback onTap;

  @override
  State<_AllAppsLauncherCard> createState() => _AllAppsLauncherCardState();
}

class _AllAppsLauncherCardState extends State<_AllAppsLauncherCard> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final isGroup = CreativeStudioFolderCatalog.isCreativeStudioGroup(
      widget.spec.id,
    );
    final isArtCraft = isArtCraftApp(widget.spec.id);
    final subtitleText = isGroup
        ? '16 Craft Studios · Folder'
        : (widget.spec.description?.trim().isNotEmpty == true
              ? widget.spec.description!.trim()
              : widget.spec.category);

    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: widget.onTap,
        child: AnimatedContainer(
          duration: UiTokens.of(context).fast,
          width: 212,
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: _hover ? c.accentTint : c.surfaceSunk,
            borderRadius: BorderRadius.circular(UiTokens.of(context).card),
            border: Border.all(
              color: _hover
                  ? c.accent.withValues(alpha: 0.5)
                  : c.borderHairline,
            ),
          ),
          child: Row(
            children: [
              if (isGroup)
                const IcAppFolderBadge(size: 38)
              else
                UiHeroShellWrapper(
                  sharedElementKey: 'app-tile:${widget.spec.id}',
                  child: IcAppIcon(
                    appId: widget.spec.id,
                    icon: widget.spec.icon,
                    accentHex: widget.spec.accentHex,
                    size: 38,
                  ),
                ),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Row(
                      children: [
                        Expanded(
                          child: Text(
                            widget.spec.name,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(
                              13,
                              weight: FontWeight.w600,
                              color: c.textStrong,
                            ),
                          ),
                        ),
                        if (isGroup)
                          Icon(
                            LucideIcons.chevronRight,
                            size: 14,
                            color: _hover ? c.accent : c.textMuted,
                          ),
                      ],
                    ),
                    const SizedBox(height: 2),
                    Text(
                      subtitleText,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        11.5,
                        color: isGroup || isArtCraft ? c.accent : c.textMuted,
                      ),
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
