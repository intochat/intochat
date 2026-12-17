import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/known_apps.dart';

export 'package:intochat_os_flutter_shell/intochat_os_ui.dart'
    show SmartAppTileSpec;

/// Categorized "All Apps" Launcher modal displaying all apps provided by the
/// desktop view (`AppTileNode` catalog) with search and dynamic category filters.
class AllAppsLauncherOverlay extends StatefulWidget {
  final List<SmartAppTileSpec> apps;
  final ValueChanged<String> onLaunchApp;
  final void Function(String studioId)? onLaunchCreativeStudio;
  final VoidCallback onClose;

  const AllAppsLauncherOverlay({
    super.key,
    this.apps = const [],
    required this.onLaunchApp,
    this.onLaunchCreativeStudio,
    required this.onClose,
  });

  @override
  State<AllAppsLauncherOverlay> createState() => _AllAppsLauncherOverlayState();
}

class _AllAppsLauncherOverlayState extends State<AllAppsLauncherOverlay> {
  final TextEditingController _searchController = TextEditingController();
  String _selectedCategory = 'All';
  bool _creativeFolderExpanded = false;
  bool _showDeveloperTools = false;

  List<String> _availableCategories() => const [
    'All',
    ...calmLauncherSurfaces,
  ];

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  List<SmartAppTileSpec> _visibleCatalogApps() {
    final seenIds = <String>{};
    final result = <SmartAppTileSpec>[];
    for (final spec in widget.apps) {
      final norm = normalizeOsAppId(spec.id);
      // Remove duplicate ArtCraft folder in favor of a single Creative Studio entry.
      if (norm == 'artcraft') continue;
      // Never dump the 16 individual Craft Studios at top level; they live inside
      // Creative Studio (or are invoked on-demand by Ino).
      if (craftStudioAppIds.contains(norm) && norm != 'creative-studio') {
        continue;
      }
      if (!seenIds.add(norm)) continue;
      if (!_showDeveloperTools && isDeveloperOrOnDemandApp(norm)) {
        continue;
      }
      result.add(spec);
    }
    return result;
  }

  List<SmartAppTileSpec> _filteredApps() {
    final q = _searchController.text.trim().toLowerCase();
    final Iterable<SmartAppTileSpec> base;
    if (q.isNotEmpty) {
      final seenIds = <String>{};
      base = widget.apps.where((spec) {
        final norm = normalizeOsAppId(spec.id);
        if (norm == 'artcraft') return false;
        return seenIds.add(norm);
      });
    } else {
      base = _visibleCatalogApps();
    }
    return base.where((spec) {
      final surface = calmSurfaceForApp(spec.id);
      if (_selectedCategory != 'All' && surface != _selectedCategory) {
        return false;
      }
      if (q.isEmpty) return true;
      return spec.name.toLowerCase().contains(q) ||
          spec.id.toLowerCase().contains(q) ||
          surface.toLowerCase().contains(q) ||
          spec.category.toLowerCase().contains(q);
    }).toList();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final filtered = _filteredApps();

    return GestureDetector(
      key: const ValueKey('all-apps-launcher-overlay'),
      behavior: HitTestBehavior.opaque,
      onTap: widget.onClose,
      child: Container(
        color: c.scrim,
        alignment: Alignment.center,
        padding: const EdgeInsets.fromLTRB(32, 28, 32, 64),
        child: GestureDetector(
          onTap: () {},
          child: UiFadeThroughTransition(
            contentKey: 'all-apps-launcher',
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 980, maxHeight: 720),
              child: UiAcrylicSurface(
                radius: tokens.panel,
                color: c.chrome,
                borderColor: c.chromeBorder,
                padding: const EdgeInsets.all(22),
                shadows: UiShadows.xl(c),
                child: AnimatedSwitcher(
                  duration: UiMotion.effectiveDuration(context, tokens.fast),
                  switchInCurve: tokens.ease,
                  child: _creativeFolderExpanded
                      ? CreativeStudioFolderSheet(
                          key: const ValueKey('launcher-creative-folder-open'),
                          onBack: () =>
                              setState(() => _creativeFolderExpanded = false),
                          onSelectStudio: (studioId) {
                            widget.onClose();
                            if (widget.onLaunchCreativeStudio != null) {
                              widget.onLaunchCreativeStudio!(studioId);
                            } else {
                              widget.onLaunchApp('creative-studio');
                            }
                          },
                        )
                      : Column(
                          key: const ValueKey('launcher-all-apps-grid'),
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            // Header row
                            Row(
                              children: [
                                Icon(
                                  LucideIcons.layoutGrid,
                                  size: 18,
                                  color: c.accent,
                                ),
                                const SizedBox(width: 10),
                                Expanded(
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        'Applications (${filtered.length})',
                                        style: UiType.textStyle(
                                          15,
                                          weight: FontWeight.w700,
                                          color: c.textStrong,
                                        ),
                                      ),
                                      Text(
                                        _showDeveloperTools
                                            ? 'Showing all surfaces including Developer & Creative Studios'
                                            : 'Ask Ino to open any specialized studio on demand',
                                        style: UiType.textStyle(
                                          12,
                                          color: c.textMuted,
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                                UiMixButton(
                                  key: const ValueKey(
                                    'all-apps-developer-toggle',
                                  ),
                                  label: 'Developer',
                                  preset: _showDeveloperTools
                                      ? UiMixButtonStyle.primary
                                      : UiMixButtonStyle.secondary,
                                  compact: true,
                                  iconData: LucideIcons.code2,
                                  onPressed: () => setState(
                                    () => _showDeveloperTools =
                                        !_showDeveloperTools,
                                  ),
                                ),
                                const SizedBox(width: 8),
                                SizedBox(
                                  width: 220,
                                  child: UiMixField(
                                    fieldKey: const ValueKey(
                                      'all-apps-search-input',
                                    ),
                                    label: '',
                                    controller: _searchController,
                                    placeholder: 'Search apps…',
                                    leadingIcon: 'search',
                                    clearable: true,
                                    autocorrect: false,
                                    onChanged: (_) => setState(() {}),
                                  ),
                                ),
                                const SizedBox(width: 10),
                                UiMixButton(
                                  key: const ValueKey('all-apps-close-btn'),
                                  label: 'Close',
                                  preset: UiMixButtonStyle.secondary,
                                  compact: true,
                                  iconData: LucideIcons.x,
                                  trailing: const UiKeyCap.flat('Esc'),
                                  onPressed: widget.onClose,
                                ),
                              ],
                            ),
                            const SizedBox(height: 14),
                            // Category filter bar
                            Align(
                              alignment: Alignment.centerLeft,
                              child: Builder(
                                builder: (context) {
                                  final cats = _availableCategories();
                                  return UiMixTabs(
                                    labels: cats,
                                    tabKeys: [
                                      for (final cat in cats)
                                        ValueKey('all-apps-cat-$cat'),
                                    ],
                                    index: cats
                                        .indexOf(_selectedCategory)
                                        .clamp(0, cats.length - 1),
                                    onChanged: (idx) => setState(
                                      () => _selectedCategory = cats[idx],
                                    ),
                                  );
                                },
                              ),
                            ),
                            const SizedBox(height: 16),
                            // Grid of apps
                            Expanded(
                              child: SingleChildScrollView(
                                child: Wrap(
                                  spacing: 12,
                                  runSpacing: 12,
                                  children: [
                                    for (final spec in filtered)
                                      _AllAppsLauncherCard(
                                        key: ValueKey(
                                          'all-apps-tile-${spec.id}',
                                        ),
                                        spec: spec,
                                        onTap: () {
                                          if (CreativeStudioFolderCatalog.isCreativeStudioGroup(
                                            spec.id,
                                          )) {
                                            setState(
                                              () => _creativeFolderExpanded =
                                                  true,
                                            );
                                            return;
                                          }
                                          widget.onClose();
                                          widget.onLaunchApp(spec.id);
                                        },
                                      ),
                                  ],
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
      ),
    );
  }
}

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
