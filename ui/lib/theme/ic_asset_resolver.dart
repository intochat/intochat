/// Unified 4-tier V8 asset resolver (Page 04 · Iconography).
/// Resolves semantic IDs (`app:*`, `brand:*`, `devicon:*`, `studio:*`, `mascot:*`)
/// as well as legacy `assets/...` paths without duplicating slug tables.
final class IcResolvedAsset {
  const IcResolvedAsset(
    this.path, {
    required this.isSvg,
    this.needsContrastWell = false,
  });

  final String path;
  final bool isSvg;
  final bool needsContrastWell;
}

abstract final class IcAssetResolver {
  static const Set<String> _brandSvgSlugs = {
    '1password',
    'anthropic',
    'claude-color',
    'clickhouse',
    'deepseek-color',
    'discord',
    'gemini-color',
    'gmail',
    'google-drive',
    'grok',
    'linear',
    'notion',
    'ollama',
    'openai',
    'openrouter',
    'qdrant',
    'qwen-color',
    'salesforce',
    'slack',
    'vaultwarden',
    'xai',
  };

  static const Set<String> _deviconSlugs = {
    'apple',
    'azure',
    'chrome',
    'cloudflare',
    'csharp',
    'dart',
    'docker',
    'dotnet',
    'flutter',
    'git',
    'github',
    'google',
    'kubernetes',
    'linux',
    'notion',
    'postgresql',
    'python',
    'redis',
    'rust',
    'salesforce',
    'slack',
    'sqlite',
    'typescript',
    'vscode',
    'windows11',
  };

  static const Set<String> _legacySvgSlugs = {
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

  static String _normalizeSlug(String raw) {
    var s = raw.trim().toLowerCase().replaceAll('\\', '/');
    if (s.contains('/')) s = s.substring(s.lastIndexOf('/') + 1);
    if (s.endsWith('.svg')) s = s.substring(0, s.length - 4);
    if (s.endsWith('.png')) s = s.substring(0, s.length - 4);
    return switch (s) {
      'postgres' => 'postgresql',
      'ic-mark' || 'ic' || 'ino' => 'intochat',
      'data-studio' => 'data_studio',
      'command-center' || 'console' => 'command_center',
      'mesh' => 'mesh_devices',
      'microsoft-azure-ai' => 'azure-ai',
      'gdrive' => 'google-drive',
      _ => s,
    };
  }

  static IcResolvedAsset resolve(String raw, {bool isAppTile = false}) {
    final trimmed = raw.trim();
    final lower = trimmed.toLowerCase();

    if (lower.startsWith('brand:') || lower.startsWith('provider:')) {
      final slug = _normalizeSlug(trimmed.substring(trimmed.indexOf(':') + 1));
      if (_brandSvgSlugs.contains(slug)) {
        return IcResolvedAsset(
          'assets/icons/brands-svg/$slug.svg',
          isSvg: true,
          needsContrastWell: true,
        );
      }
      if (_legacySvgSlugs.contains(slug)) {
        return IcResolvedAsset(
          'assets/icons/svg/$slug.svg',
          isSvg: true,
          needsContrastWell: true,
        );
      }
    }

    if (lower.startsWith('devicon:')) {
      final slug = _normalizeSlug(trimmed.substring('devicon:'.length));
      if (_deviconSlugs.contains(slug)) {
        return IcResolvedAsset('assets/icons/devicons/$slug.svg', isSvg: true);
      }
    }

    if (lower.startsWith('studio:')) {
      final slug = _normalizeSlug(trimmed.substring('studio:'.length));
      return IcResolvedAsset('assets/brands/artcraft/$slug.png', isSvg: false);
    }

    if (lower.startsWith('mascot:')) {
      final slug = _normalizeSlug(trimmed.substring('mascot:'.length));
      return IcResolvedAsset('assets/icons/mascots/$slug.png', isSvg: false);
    }

    if (lower.startsWith('app:')) {
      final slug = _normalizeSlug(trimmed.substring('app:'.length));
      if (_legacySvgSlugs.contains(slug)) {
        return IcResolvedAsset('assets/icons/svg/$slug.svg', isSvg: true);
      }
      return IcResolvedAsset('assets/icons/apps/$slug.png', isSvg: false);
    }

    if (trimmed.endsWith('.svg') && trimmed.startsWith('assets/')) {
      return IcResolvedAsset(
        trimmed,
        isSvg: true,
        needsContrastWell: trimmed.contains('brands-svg/'),
      );
    }

    if (trimmed.contains('assets/brands/artcraft/') ||
        trimmed.contains('assets/icons/mascots/')) {
      return IcResolvedAsset(trimmed, isSvg: false);
    }

    final slug = _normalizeSlug(trimmed);
    if (!isAppTile && _brandSvgSlugs.contains(slug)) {
      return IcResolvedAsset(
        'assets/icons/brands-svg/$slug.svg',
        isSvg: true,
        needsContrastWell: true,
      );
    }
    if (!isAppTile && _deviconSlugs.contains(slug)) {
      return IcResolvedAsset('assets/icons/devicons/$slug.svg', isSvg: true);
    }
    if (_legacySvgSlugs.contains(slug)) {
      return IcResolvedAsset('assets/icons/svg/$slug.svg', isSvg: true);
    }
    if (trimmed.startsWith('assets/')) {
      return IcResolvedAsset(trimmed, isSvg: trimmed.endsWith('.svg'));
    }
    return IcResolvedAsset(
      isAppTile
          ? 'assets/icons/apps/$slug.png'
          : 'assets/icons/brands/$slug.png',
      isSvg: false,
    );
  }
}
