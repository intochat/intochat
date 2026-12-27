import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';

import '../design/ic_app_tile.dart';
import '../design/ic_icon.dart';
import '../design/ic_theme.dart';

final class IcBrandIcon extends StatelessWidget {
  const IcBrandIcon({
    super.key,
    required this.assetId,
    this.size = 24,
    this.isAppTile = false,
  });

  final String assetId;
  final double size;
  final bool isAppTile;

  static const Set<String> _svgSlugs = {
    'intochat',
    'openai',
    'anthropic',
    'google',
    'openrouter',
    'ollama',
    'xai',
    'qwen',
    'azure-ai',
    'postgresql',
    'sqlite',
    'clickhouse',
    'qdrant',
    'relatedb',
    'orleans',
    'aspire',
    'devui',
    'dotnet',
    'docker',
    'github',
    'linear',
    'gmail',
    'gdrive',
    'salesforce',
    '1password',
    'vaultwarden',
    'discord',
    'muncly',
    'brain',
    'browser',
    'calculator',
    'calls',
    'chat',
    'command_center',
    'companion',
    'data_studio',
    'devtools',
    'files',
    'gallery',
    'markdraw',
    'marketplace',
    'mesh_devices',
    'notes',
    'profile',
    'settings',
    'spaces',
    'tasks',
    'vault',
  };

  static String? _trySvgSlug(String raw) {
    var s = raw.trim().toLowerCase().replaceAll('\\', '/');
    if (s.startsWith('provider:')) s = s.substring('provider:'.length);
    if (s.contains('/')) s = s.substring(s.lastIndexOf('/') + 1);
    if (s.endsWith('.svg')) s = s.substring(0, s.length - 4);
    if (s.endsWith('.png')) s = s.substring(0, s.length - 4);
    s = switch (s) {
      'postgres' => 'postgresql',
      'ic-mark' || 'ic' || 'ino' => 'intochat',
      'data-studio' => 'data_studio',
      'command-center' || 'console' => 'command_center',
      'mesh' => 'mesh_devices',
      'microsoft-azure-ai' => 'azure-ai',
      _ => s,
    };
    return _svgSlugs.contains(s) ? s : null;
  }

  static String resolveAssetPath(String raw, {required bool isAppTile}) {
    final trimmed = raw.trim();
    if (trimmed.endsWith('.svg') && trimmed.startsWith('assets/')) {
      return trimmed;
    }
    if (!trimmed.contains('assets/brands/artcraft/') &&
        !trimmed.contains('assets/icons/mascots/')) {
      final slug = _trySvgSlug(trimmed);
      if (slug != null) return 'assets/icons/svg/$slug.svg';
    }
    if (trimmed.startsWith('assets/')) return trimmed;
    final slug = trimmed.toLowerCase();
    return isAppTile
        ? 'assets/icons/apps/$slug.png'
        : 'assets/icons/brands/$slug.png';
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final path = resolveAssetPath(assetId, isAppTile: isAppTile);
    if (isAppTile) {
      return IcAppTile(brandAsset: path, icon: assetId, size: size);
    }
    if (path.endsWith('.svg')) {
      return ClipRRect(
        borderRadius: BorderRadius.circular(size * 0.22),
        child: SvgPicture.asset(
          path,
          width: size,
          height: size,
          fit: BoxFit.contain,
          placeholderBuilder: (_) =>
              IcIcon(name: assetId, size: size * 0.75, color: t.colors.accent),
        ),
      );
    }
    return ClipRRect(
      borderRadius: BorderRadius.circular(size * 0.2),
      child: Image.asset(
        path,
        width: size,
        height: size,
        fit: BoxFit.contain,
        errorBuilder: (_, _, _) =>
            IcIcon(name: assetId, size: size * 0.75, color: t.colors.accent),
      ),
    );
  }
}
