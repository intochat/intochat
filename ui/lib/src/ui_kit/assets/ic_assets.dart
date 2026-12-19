/// Typed asset entry for the IntoChat OS UI Kit & Widgetbook Asset Gallery.
final class IcAssetEntry {
  const IcAssetEntry(this.name, this.path, this.category);

  final String name;
  final String path;
  final String category;

  bool get isSvg => path.endsWith('.svg');
  bool get isPng => path.endsWith('.png');
  bool get isLottieJson => path.endsWith('.json');
}

/// Strongly-typed registry of all bundled UI assets (zero raw string paths).
abstract final class IcAssets {
  static const brandMark = 'assets/brand/ic-mark.svg';

  static const studioLogos = <IcAssetEntry>[
    IcAssetEntry('ArtCraft', 'assets/brands/artcraft/artcraft.png', 'Studios'),
    IcAssetEntry('CADCraft', 'assets/brands/artcraft/cadcraft.png', 'Studios'),
    IcAssetEntry('DeckCraft', 'assets/brands/artcraft/deckcraft.png', 'Studios'),
    IcAssetEntry('DesignCraft', 'assets/brands/artcraft/designcraft.png', 'Studios'),
    IcAssetEntry('EffectCraft', 'assets/brands/artcraft/effectcraft.png', 'Studios'),
    IcAssetEntry('FigCraft', 'assets/brands/artcraft/figcraft.png', 'Studios'),
    IcAssetEntry('FilmCraft', 'assets/brands/artcraft/filmcraft.png', 'Studios'),
    IcAssetEntry('GridCraft', 'assets/brands/artcraft/gridcraft.png', 'Studios'),
    IcAssetEntry('LightCraft', 'assets/brands/artcraft/lightcraft.png', 'Studios'),
    IcAssetEntry('MaterialCraft', 'assets/brands/artcraft/materialcraft.png', 'Studios'),
    IcAssetEntry('PDFCraft', 'assets/brands/artcraft/pdfcraft.png', 'Studios'),
    IcAssetEntry('PhotoCraft', 'assets/brands/artcraft/photocraft.png', 'Studios'),
    IcAssetEntry('SolidCraft', 'assets/brands/artcraft/solidcraft.png', 'Studios'),
    IcAssetEntry('SoundCraft', 'assets/brands/artcraft/soundcraft.png', 'Studios'),
    IcAssetEntry('TextureCraft', 'assets/brands/artcraft/texturecraft.png', 'Studios'),
    IcAssetEntry('VectorCraft', 'assets/brands/artcraft/vectorcraft.png', 'Studios'),
    IcAssetEntry('WordCraft', 'assets/brands/artcraft/wordcraft.png', 'Studios'),
  ];

  static const providerLogos = <IcAssetEntry>[
    IcAssetEntry('Anthropic', 'assets/brands/providers/anthropic.svg', 'Providers'),
    IcAssetEntry('Foundry', 'assets/brands/providers/foundry.svg', 'Providers'),
    IcAssetEntry('Google', 'assets/brands/providers/google.svg', 'Providers'),
    IcAssetEntry('Ollama', 'assets/brands/providers/ollama.svg', 'Providers'),
    IcAssetEntry('OpenAI', 'assets/brands/providers/openai.svg', 'Providers'),
    IcAssetEntry('OpenRouter', 'assets/brands/providers/openrouter.svg', 'Providers'),
    IcAssetEntry('Qwen', 'assets/brands/providers/qwen.svg', 'Providers'),
    IcAssetEntry('xAI', 'assets/brands/providers/xai.svg', 'Providers'),
  ];

  static const ecosystemBrands = <IcAssetEntry>[
    IcAssetEntry('IntoChat Mark', 'assets/brands/ic-mark.svg', 'Ecosystem'),
    IcAssetEntry('Aspire', 'assets/brands/aspire-icon-32.svg', 'Ecosystem'),
    IcAssetEntry('Bitcoin', 'assets/brands/bitcoin.svg', 'Ecosystem'),
    IcAssetEntry('DevUI', 'assets/brands/devui.svg', 'Ecosystem'),
    IcAssetEntry('Docker', 'assets/brands/docker.svg', 'Ecosystem'),
    IcAssetEntry('DotNet', 'assets/brands/dotnet.svg', 'Ecosystem'),
    IcAssetEntry('GitHub', 'assets/brands/github.svg', 'Ecosystem'),
    IcAssetEntry('Gmail', 'assets/brands/gmail.svg', 'Ecosystem'),
    IcAssetEntry('Muncly', 'assets/brands/muncly.svg', 'Ecosystem'),
    IcAssetEntry('Orleans', 'assets/brands/orleans.svg', 'Ecosystem'),
    IcAssetEntry('Salesforce', 'assets/brands/salesforce.svg', 'Ecosystem'),
    IcAssetEntry('Widgetbook', 'assets/brands/widgetbook.svg', 'Ecosystem'),
  ];

  static const systemIcons = <IcAssetEntry>[
    IcAssetEntry('GI Inhibition Link', 'assets/icons/gi_inhibition_link.svg', 'Icons'),
    IcAssetEntry('GI Mastery Seal', 'assets/icons/gi_mastery_seal.svg', 'Icons'),
    IcAssetEntry('GI Neuron Glyph', 'assets/icons/gi_neuron_glyph.svg', 'Icons'),
    IcAssetEntry('GI Skill Bundle', 'assets/icons/gi_skill_bundle.svg', 'Icons'),
    IcAssetEntry('LAN Mesh Node', 'assets/icons/lan_mesh_node.svg', 'Icons'),
    IcAssetEntry('OS Badge Files', 'assets/icons/os_badge_files.svg', 'Icons'),
    IcAssetEntry('OS Badge Ino', 'assets/icons/os_badge_ino.svg', 'Icons'),
    IcAssetEntry('OS Badge Marketplace', 'assets/icons/os_badge_marketplace.svg', 'Icons'),
    IcAssetEntry('OS Badge Settings', 'assets/icons/os_badge_settings.svg', 'Icons'),
    IcAssetEntry('PIN Vault Shield', 'assets/icons/pin_vault_shield.svg', 'Icons'),
    IcAssetEntry('Resonance Wave', 'assets/icons/resonance_wave.svg', 'Icons'),
    IcAssetEntry('Studio ArtCraft', 'assets/icons/studio_artcraft.svg', 'Icons'),
    IcAssetEntry('Studio GridCraft', 'assets/icons/studio_gridcraft.svg', 'Icons'),
  ];

  static const illustrations = <IcAssetEntry>[
    IcAssetEntry('Empty Files', 'assets/illustrations/empty_files.svg', 'Illustrations'),
    IcAssetEntry('Empty Ino Brain', 'assets/illustrations/empty_ino_brain.svg', 'Illustrations'),
    IcAssetEntry('Empty Marketplace', 'assets/illustrations/empty_marketplace.svg', 'Illustrations'),
    IcAssetEntry('Empty Vault', 'assets/illustrations/empty_vault.svg', 'Illustrations'),
    IcAssetEntry('Error Boundary Calm', 'assets/illustrations/error_boundary_calm.svg', 'Illustrations'),
    IcAssetEntry('Onboarding GI Compounding', 'assets/illustrations/onboarding_gi_compounding.svg', 'Illustrations'),
  ];

  static const mascotIds = ['ino', 'sizzy', 'yasya'];
  static const mascotStates = [
    'idle',
    'listening',
    'thinking',
    'speaking',
    'acting',
    'happy',
    'sleeping',
    'error',
  ];

  static String mascotLottie(String mascotId, String state) =>
      'assets/lottie/mascots/$mascotId/${mascotId}_$state.json';

  static const systemLotties = <IcAssetEntry>[
    IcAssetEntry('Brain Resonance', 'assets/lottie/brain_resonance.json', 'Lottie'),
    IcAssetEntry('Empty Brain', 'assets/lottie/empty_brain.json', 'Lottie'),
    IcAssetEntry('Loading Orbit', 'assets/lottie/loading_orbit.json', 'Lottie'),
    IcAssetEntry('Skill Mastery', 'assets/lottie/skill_mastery.json', 'Lottie'),
    IcAssetEntry('Status Success', 'assets/lottie/status_success.json', 'Lottie'),
    IcAssetEntry('Vault Lock', 'assets/lottie/vault_lock.json', 'Lottie'),
  ];
}
