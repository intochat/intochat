import 'package:flutter/material.dart';

import 'ino_orb_v2.dart';

/// Selectable Living Mascot identities (Option 2B: visual + subtle flavor).
enum MascotId {
  ino,
  sizzy,
  yasya;

  /// Parses a persisted string id back to [MascotId], defaulting to [ino].
  static MascotId fromId(String? raw) => switch (raw?.trim().toLowerCase()) {
    'sizzy' => MascotId.sizzy,
    'yasya' => MascotId.yasya,
    _ => MascotId.ino,
  };
}

/// Metadata, palette accents, subtle Option 2B micro-copy, default TTS voice
/// preset, and Lottie asset path resolver for a Living Mascot.
@immutable
final class MascotPersona {
  const MascotPersona({
    required this.id,
    required this.displayName,
    required this.species,
    required this.tagline,
    required this.accentColor,
    required this.secondaryColor,
    required this.defaultTtsVoice,
    required this.neutralGreeting,
    required this.flavorGreeting,
    required this.flavorLabels,
  });

  final MascotId id;
  final String displayName;
  final String species;
  final String tagline;
  final Color accentColor;
  final Color secondaryColor;
  final String defaultTtsVoice;
  final String neutralGreeting;
  final String flavorGreeting;
  final Map<InoPersonaState, String> flavorLabels;

  /// Resolves the 60fps Lottie JSON asset path for any of the 8 persona states.
  String assetPathFor(InoPersonaState state) =>
      'assets/lottie/mascots/${id.name}/${id.name}_${state.name}.json';

  /// Returns the greeting micro-copy respecting Option 2B's flavor toggle.
  String greeting({bool matchPersonalityFlavor = true}) =>
      matchPersonalityFlavor ? flavorGreeting : neutralGreeting;

  /// Returns the status label for [state], optionally with subtle mascot flavor.
  String labelFor(InoPersonaState state, {bool matchPersonalityFlavor = true}) {
    if (!matchPersonalityFlavor) {
      return MascotPersonas.neutralLabelFor(state);
    }
    return flavorLabels[state] ?? MascotPersonas.neutralLabelFor(state);
  }
}

/// Registry of all Living Mascot personas (Ino, Sizzy, Yasya).
abstract final class MascotPersonas {
  static const MascotPersona ino = MascotPersona(
    id: MascotId.ino,
    displayName: 'Ino',
    species: 'Luminous Cloud Companion',
    tagline: 'Calm, crisp Warm-Paper & Action-Blue companion.',
    accentColor: Color(0xFF1F5EFF),
    secondaryColor: Color(0xFF93C5FD),
    defaultTtsVoice: 'ino-warm-neutral',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Ready whenever you are.',
    flavorLabels: {
      InoPersonaState.idle: 'Ready',
      InoPersonaState.listening: 'Listening…',
      InoPersonaState.thinking: 'Thinking…',
      InoPersonaState.speaking: 'Speaking',
      InoPersonaState.acting: 'Working…',
      InoPersonaState.happy: 'All set!',
      InoPersonaState.sleeping: 'Resting…',
      InoPersonaState.error: 'Needs attention',
    },
  );

  static const MascotPersona sizzy = MascotPersona(
    id: MascotId.sizzy,
    displayName: 'Sizzy',
    species: 'Seal-Lynx-Point Ragdoll Cat',
    tagline: 'Fluffy cream cat with white mittens & bright blue eyes.',
    accentColor: Color(0xFF38BDF8),
    secondaryColor: Color(0xFF947F70),
    defaultTtsVoice: 'sizzy-soft-alto',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Ears perked — what are we tackling?',
    flavorLabels: {
      InoPersonaState.idle: 'Purring nearby',
      InoPersonaState.listening: 'Ears perked…',
      InoPersonaState.thinking: 'Pondering…',
      InoPersonaState.speaking: 'Sharing…',
      InoPersonaState.acting: 'On the prowl…',
      InoPersonaState.happy: 'Purr-fect!',
      InoPersonaState.sleeping: 'Catnapping…',
      InoPersonaState.error: 'Hmm, needs a look',
    },
  );

  static const MascotPersona yasya = MascotPersona(
    id: MascotId.yasya,
    displayName: 'Yasya',
    species: 'Apricot Maltipoo Pup',
    tagline: 'Fluffy apricot pup with a topknot puff & pink harness.',
    accentColor: Color(0xFFF48FB1),
    secondaryColor: Color(0xFFE8AE74),
    defaultTtsVoice: 'yasya-bright-warm',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Tail wagging — ready to help!',
    flavorLabels: {
      InoPersonaState.idle: 'Ready to fetch',
      InoPersonaState.listening: 'All ears…',
      InoPersonaState.thinking: 'Sniffing it out…',
      InoPersonaState.speaking: 'Telling you…',
      InoPersonaState.acting: 'Fetching…',
      InoPersonaState.happy: 'Yay, done!',
      InoPersonaState.sleeping: 'Curled up…',
      InoPersonaState.error: 'Ruff spot — check this',
    },
  );

  static const List<MascotPersona> all = [ino, sizzy, yasya];

  static MascotPersona of(MascotId id) => switch (id) {
    MascotId.ino => ino,
    MascotId.sizzy => sizzy,
    MascotId.yasya => yasya,
  };

  static String neutralLabelFor(InoPersonaState state) => switch (state) {
    InoPersonaState.idle => 'Ready',
    InoPersonaState.listening => 'Listening…',
    InoPersonaState.thinking => 'Thinking…',
    InoPersonaState.speaking => 'Speaking',
    InoPersonaState.acting => 'Working…',
    InoPersonaState.happy => 'Done',
    InoPersonaState.sleeping => 'Sleeping',
    InoPersonaState.error => 'Needs attention',
  };
}
