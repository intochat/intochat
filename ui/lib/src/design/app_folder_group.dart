import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../primitives/button.dart';
import '../primitives/field.dart';
import '../primitives/layout_primitives.dart';
import '../theme/mix_tokens.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_shadows.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'app_tile.dart';

/// Metadata for one member app inside an OS App Folder Group (such as the
/// 16 craft studios inside **Creative Studio**).
@immutable
class IcFolderMemberApp {
  const IcFolderMemberApp({
    required this.id,
    required this.title,
    required this.subtitle,
    required this.category,
    required this.extensionsLabel,
  });

  final String id;
  final String title;
  final String subtitle;
  final String category;
  final String extensionsLabel;
}

/// Canonical Creative Studio App Group catalog (16 craft studios organized into
/// 4 human creative disciplines, powered by the single `app.creative-studio`
/// neuron without dock clutter).
abstract final class CreativeStudioFolderCatalog {
  static const String groupAppId = 'creative-studio';

  static const List<String> previewStudioIds = [
    'photocraft',
    'filmcraft',
    'vectorcraft',
    'solidcraft',
  ];

  static const List<String> categories = [
    'All',
    'Photo & Raster',
    'Video & Audio',
    'Vector & UI',
    '3D, CAD & Docs',
  ];

  static const List<IcFolderMemberApp> studios = [
    IcFolderMemberApp(
      id: 'photocraft',
      title: 'PhotoCraft',
      subtitle: 'Layered Raster & Photo Studio',
      category: 'Photo & Raster',
      extensionsLabel: '.png .jpg .webp .psd',
    ),
    IcFolderMemberApp(
      id: 'lightcraft',
      title: 'LightCraft',
      subtitle: 'RAW Photo Development & Grading',
      category: 'Photo & Raster',
      extensionsLabel: '.dng .cr3 .nef .arw',
    ),
    IcFolderMemberApp(
      id: 'texturecraft',
      title: 'TextureCraft',
      subtitle: '3D PBR Texture Painting',
      category: 'Photo & Raster',
      extensionsLabel: '.tcproj .hdr .exr',
    ),
    IcFolderMemberApp(
      id: 'materialcraft',
      title: 'MaterialCraft',
      subtitle: 'Procedural PBR Material Graphs',
      category: 'Photo & Raster',
      extensionsLabel: '.mcproj .sbsar',
    ),
    IcFolderMemberApp(
      id: 'filmcraft',
      title: 'FilmCraft',
      subtitle: 'Non-Linear Video Editor',
      category: 'Video & Audio',
      extensionsLabel: '.mp4 .mov .mkv',
    ),
    IcFolderMemberApp(
      id: 'effectcraft',
      title: 'EffectCraft',
      subtitle: 'Motion Graphics & VFX Compositor',
      category: 'Video & Audio',
      extensionsLabel: '.ecproj .exr',
    ),
    IcFolderMemberApp(
      id: 'soundcraft',
      title: 'SoundCraft',
      subtitle: 'Digital Audio Workstation',
      category: 'Video & Audio',
      extensionsLabel: '.wav .flac .mp3',
    ),
    IcFolderMemberApp(
      id: 'vectorcraft',
      title: 'VectorCraft',
      subtitle: 'Vector Illustration & Bézier Studio',
      category: 'Vector & UI',
      extensionsLabel: '.svg .ai .eps',
    ),
    IcFolderMemberApp(
      id: 'figcraft',
      title: 'FigCraft',
      subtitle: 'Interface & UX Prototyping',
      category: 'Vector & UI',
      extensionsLabel: '.fig .figcraft',
    ),
    IcFolderMemberApp(
      id: 'designcraft',
      title: 'DesignCraft',
      subtitle: 'Page Layout & Publishing',
      category: 'Vector & UI',
      extensionsLabel: '.dcproj .idml',
    ),
    IcFolderMemberApp(
      id: 'deckcraft',
      title: 'DeckCraft',
      subtitle: 'Presentations & Slide Decks',
      category: 'Vector & UI',
      extensionsLabel: '.pptx .key .odp',
    ),
    IcFolderMemberApp(
      id: 'solidcraft',
      title: 'SolidCraft',
      subtitle: '3D Modeling, Sculpting & Scenes',
      category: '3D, CAD & Docs',
      extensionsLabel: '.glb .gltf .obj .fbx',
    ),
    IcFolderMemberApp(
      id: 'cadcraft',
      title: 'CADCraft',
      subtitle: 'Parametric 2D/3D CAD Drafting',
      category: '3D, CAD & Docs',
      extensionsLabel: '.step .iges .dxf',
    ),
    IcFolderMemberApp(
      id: 'pdfcraft',
      title: 'PdfCraft',
      subtitle: 'PDF Editor, Organizer & Redactor',
      category: '3D, CAD & Docs',
      extensionsLabel: '.pdf',
    ),
    IcFolderMemberApp(
      id: 'wordcraft',
      title: 'WordCraft',
      subtitle: 'Document & Word Processor',
      category: '3D, CAD & Docs',
      extensionsLabel: '.docx .rtf .odt',
    ),
    IcFolderMemberApp(
      id: 'gridcraft',
      title: 'GridCraft',
      subtitle: 'Spreadsheet & Pivot Engine',
      category: '3D, CAD & Docs',
      extensionsLabel: '.xlsx .csv .tsv',
    ),
  ];

  static bool isCreativeStudioGroup(String rawId) {
    final norm = rawId.trim().toLowerCase();
    return norm == 'creative-studio' ||
        norm == 'app.creative-studio' ||
        norm == 'artcraft' ||
        norm == 'artcraft:artcraft';
  }
}

/// Android / macOS / Windows 11-style **2×2 mini-icon squircle folder badge**.
class IcAppFolderBadge extends StatelessWidget {
  const IcAppFolderBadge({
    super.key,
    this.previewIds = CreativeStudioFolderCatalog.previewStudioIds,
    this.size = 38,
  });

  final List<String> previewIds;
  final double size;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final radius = size * 0.24;
    final miniSize = (size - 10) / 2;
    final ids = previewIds.take(4).toList();

    return Container(
      width: size,
      height: size,
      padding: const EdgeInsets.all(3.5),
      decoration: BoxDecoration(
        color: c.surfaceElevated.withValues(alpha: 0.92),
        borderRadius: BorderRadius.circular(radius),
        border: Border.all(
          color: c.isGlass ? c.specularBorder : c.borderHairline,
        ),
        boxShadow: UiShadows.xs(c),
      ),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              if (ids.isNotEmpty) IcAppIcon(appId: ids[0], size: miniSize),
              if (ids.length > 1) IcAppIcon(appId: ids[1], size: miniSize),
            ],
          ),
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              if (ids.length > 2) IcAppIcon(appId: ids[2], size: miniSize),
              if (ids.length > 3) IcAppIcon(appId: ids[3], size: miniSize),
            ],
          ),
        ],
      ),
    );
  }
}

/// Interactive OS App Folder view showing all 16 Creative Studio craft apps
/// with bespoke `IcAppIcon` vector badges, instant search, and category tabs.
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
            .borderRadius(BorderRadiusGeometryMix.all(UiMixTokens.cardRadius()))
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
              AnimationConfig.curve(
                duration: tokens.fast,
                curve: tokens.ease,
              ),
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
                      style: type.meta.copyWith(
                        fontSize: 11.5,
                        color: c.muted,
                      ),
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
