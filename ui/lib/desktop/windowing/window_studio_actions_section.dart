import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Set of standalone ArtCraft studio and 3D compartment app identifiers whose
/// window title bar `...` popover exposes OS-level studio & AI actions.
const Set<String> kArtCraftStudioWindowAppIds = {
  'artcraft',
  'creative-studio',
  'photocraft',
  'filmcraft',
  'vectorcraft',
  'lightcraft',
  'effectcraft',
  'designcraft',
  'pdfcraft',
  'wordcraft',
  'soundcraft',
  'deckcraft',
  'cadcraft',
  'gridcraft',
  'figcraft',
  'texturecraft',
  'materialcraft',
  'solidcraft',
  'blender',
};

/// Returns `true` when [rawAppId] identifies one of the 16 standalone ArtCraft
/// studios, the ArtCraft Suite Hub, or the isolated Blender 3D compartment.
bool isArtCraftStudioWindowApp(String rawAppId) {
  var clean = rawAppId.trim().toLowerCase();
  if (clean.startsWith('app.')) {
    clean = clean.substring(4);
  } else if (clean.startsWith('artcraft:')) {
    clean = clean.substring('artcraft:'.length);
  }
  return kArtCraftStudioWindowAppIds.contains(clean);
}

/// OS-level Studio & AI actions section rendered inside the window title bar's
/// `...` options popover for frameless ArtCraft studio windows (replacing any
/// inner studio double-chrome bar).
class WindowStudioActionsSection extends StatelessWidget {
  const WindowStudioActionsSection({
    super.key,
    required this.studioTitle,
    this.onAskCreativeDirector,
    this.onRevealInFiles,
    this.onShareToSpaceChannel,
  });

  final String studioTitle;
  final VoidCallback? onAskCreativeDirector;
  final VoidCallback? onRevealInFiles;
  final VoidCallback? onShareToSpaceChannel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    if (onAskCreativeDirector == null &&
        onRevealInFiles == null &&
        onShareToSpaceChannel == null) {
      return const SizedBox.shrink();
    }

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Divider(height: 1, color: c.borderHairline),
        const SizedBox(height: 8),
        Text(
          'STUDIO & AI ACTIONS',
          style: UiType.textStyle(
            12,
            weight: FontWeight.w700,
            color: c.textMuted,
          ),
        ),
        const SizedBox(height: 6),
        if (onAskCreativeDirector != null) ...[
          UiMixButton.preset(
            key: const ValueKey('window-studio-ask-director-btn'),
            label: 'Ask @creative-director',
            style: UiMixButtonStyle.primary,
            compact: true,
            iconData: LucideIcons.sparkles,
            onPressed: onAskCreativeDirector,
          ),
          const SizedBox(height: 6),
        ],
        if (onRevealInFiles != null) ...[
          UiMixButton.preset(
            key: const ValueKey('window-studio-reveal-files-btn'),
            label: 'Reveal Document in Files',
            style: UiMixButtonStyle.secondary,
            compact: true,
            iconData: LucideIcons.folderOpen,
            onPressed: onRevealInFiles,
          ),
          const SizedBox(height: 6),
        ],
        if (onShareToSpaceChannel != null) ...[
          UiMixButton.preset(
            key: const ValueKey('window-studio-share-space-btn'),
            label: 'Share to Space Channel',
            style: UiMixButtonStyle.secondary,
            compact: true,
            iconData: LucideIcons.share2,
            onPressed: onShareToSpaceChannel,
          ),
          const SizedBox(height: 6),
        ],
      ],
    );
  }
}
