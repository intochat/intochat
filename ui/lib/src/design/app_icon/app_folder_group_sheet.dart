part of 'app_folder_group.dart';

class CreativeStudioFolderSheet extends StatefulWidget {
  const CreativeStudioFolderSheet({
    super.key,
    required this.onSelectStudio,
    this.onBack,
    this.compact = false,
  });

  final ValueChanged<String> onSelectStudio;
  final VoidCallback? onBack;
  final bool compact;

  @override
  State<CreativeStudioFolderSheet> createState() =>
      _CreativeStudioFolderSheetState();
}

class _CreativeStudioFolderSheetState extends State<CreativeStudioFolderSheet> {
  final TextEditingController _search = TextEditingController();
  int _categoryIndex = 0;

  @override
  void dispose() {
    _search.dispose();
    super.dispose();
  }

  List<IcFolderMemberApp> _filtered() {
    final q = _search.text.trim().toLowerCase();
    final cat = CreativeStudioFolderCatalog.categories[_categoryIndex];
    return CreativeStudioFolderCatalog.studios.where((s) {
      if (cat != 'All' && s.category != cat) return false;
      if (q.isEmpty) return true;
      return s.title.toLowerCase().contains(q) ||
          s.subtitle.toLowerCase().contains(q) ||
          s.extensionsLabel.toLowerCase().contains(q);
    }).toList();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    final studios = _filtered();

    return Column(
      key: const ValueKey('creative-studio-folder-sheet'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: widget.compact ? MainAxisSize.min : MainAxisSize.max,
      children: [
        Row(
          children: [
            if (widget.onBack != null) ...[
              UiMixButton.preset(
                key: const ValueKey('folder-back-to-all-apps'),
                label: 'All Apps',
                style: UiMixButtonStyle.ghost,
                compact: true,
                iconData: LucideIcons.arrowLeft,
                onPressed: widget.onBack,
              ),
              const SizedBox(width: 8),
            ],
            const IcAppFolderBadge(size: 32),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisSize: MainAxisSize.min,
                children: [
                  Text(
                    'Creative Studio',
                    style: type.title.copyWith(
                      fontSize: 15,
                      fontWeight: FontWeight.w700,
                      color: c.strong,
                    ),
                  ),
                  Text(
                    '16 Craft Studios · Photo, Video, Audio, Vector, 3D & Docs',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: type.meta.copyWith(fontSize: 11.5, color: c.muted),
                  ),
                ],
              ),
            ),
            SizedBox(
              width: widget.compact ? 190 : 240,
              child: UiMixField(
                fieldKey: const ValueKey('creative-folder-search'),
                label: '',
                controller: _search,
                placeholder: 'Find studio or format…',
                leadingIcon: 'search',
                clearable: true,
                autocorrect: false,
                onChanged: (_) => setState(() {}),
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        Align(
          alignment: Alignment.centerLeft,
          child: UiMixTabs(
            labels: CreativeStudioFolderCatalog.categories,
            index: _categoryIndex,
            onChanged: (idx) => setState(() => _categoryIndex = idx),
          ),
        ),
        const SizedBox(height: 14),
        Flexible(
          fit: widget.compact ? FlexFit.loose : FlexFit.tight,
          child: SingleChildScrollView(
            primary: false,
            child: Wrap(
              spacing: 10,
              runSpacing: 10,
              children: [
                for (final studio in studios)
                  _FolderStudioTile(
                    key: ValueKey('folder-studio-${studio.id}'),
                    studio: studio,
                    tokens: tokens,
                    onTap: () => widget.onSelectStudio(studio.id),
                  ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

class _FolderStudioTile extends StatelessWidget {
  const _FolderStudioTile({
    super.key,
    required this.studio,
    required this.tokens,
    required this.onTap,
  });

  final IcFolderMemberApp studio;
  final UiTokens tokens;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);

    return NakedButton(
      semanticLabel: '${studio.title} — ${studio.subtitle}',
      onPressed: onTap,
      builder: (context, state, _) {
        final hovered = state.isHovered;
        final focused = state.isFocused;
        final style = BoxStyler()
            .width(212)
            .padding(EdgeInsetsGeometryMix.all(11))
            .borderRadius(BorderRadiusGeometryMix.circular(tokens.card))
            .color(hovered ? c.accentTint : c.surface)
            .border(
              BoxBorderMix.all(
                BorderSideMix.color(
                  focused
                      ? c.focus
                      : hovered
                      ? c.accent.withValues(alpha: 0.45)
                      : c.hairline,
                ).width(focused ? 1.5 : 1.0),
              ),
            )
            .animate(
              AnimationConfig.curve(duration: tokens.fast, curve: tokens.ease),
            );

        return Box(
          style: style,
          child: Row(
            children: [
              IcAppIcon(appId: studio.id, size: 38),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(
                      studio.title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: type.body.copyWith(
                        fontSize: 13,
                        fontWeight: FontWeight.w600,
                        color: c.strong,
                      ),
                    ),
                    const SizedBox(height: 1),
                    Text(
                      studio.subtitle,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: type.meta.copyWith(fontSize: 11.5, color: c.muted),
                    ),
                    const SizedBox(height: 3),
                    Text(
                      studio.extensionsLabel,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(
                        11.5,
                        weight: FontWeight.w500,
                        color: hovered ? c.accent : c.subtle,
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}
