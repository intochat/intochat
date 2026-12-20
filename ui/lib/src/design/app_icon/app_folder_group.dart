import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'ic_app_icon.dart';

part 'app_folder_group_sheet.dart';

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


