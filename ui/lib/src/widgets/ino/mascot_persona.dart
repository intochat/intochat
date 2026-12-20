import 'package:flutter/material.dart';

import 'living_mascot.dart';

enum MascotId {
  ino,
  sizzy,
  yasya,
  vex,
  ember,
  mochi,
  nyx,
  pip,
  bramble,
  kumo;

  static MascotId fromId(String? raw) => switch (raw?.trim().toLowerCase()) {
    'sizzy' => MascotId.sizzy,
    'yasya' => MascotId.yasya,
    'vex' => MascotId.vex,
    'ember' => MascotId.ember,
    'mochi' => MascotId.mochi,
    'nyx' => MascotId.nyx,
    'pip' => MascotId.pip,
    'bramble' => MascotId.bramble,
    'kumo' => MascotId.kumo,
    _ => MascotId.ino,
  };
}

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

  String get lottieArchivePath =>
      'assets/lottie/mascots/${id.name}/${id.name}.lottie';

  String assetPathFor(InoPersonaState state) =>
      'assets/lottie/mascots/${id.name}/${id.name}_${state.name}.json';

  String greeting({bool matchPersonalityFlavor = true}) =>
      matchPersonalityFlavor ? flavorGreeting : neutralGreeting;

  String labelFor(InoPersonaState state, {bool matchPersonalityFlavor = true}) {
    if (!matchPersonalityFlavor) {
      return MascotPersonas.neutralLabelFor(state);
    }
    return flavorLabels[state] ?? MascotPersonas.neutralLabelFor(state);
  }
}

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

  static const MascotPersona vex = MascotPersona(
    id: MascotId.vex,
    displayName: 'Vex',
    species: 'Cyber Fox Automaton',
    tagline: 'Sharp-witted geometric fox with glowing neon visor ears.',
    accentColor: Color(0xFF6366F1),
    secondaryColor: Color(0xFF22D3EE),
    defaultTtsVoice: 'vex-crisp-synth',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Signal locked — what are we shipping?',
    flavorLabels: {
      InoPersonaState.idle: 'On standby',
      InoPersonaState.listening: 'Scanning…',
      InoPersonaState.thinking: 'Computing…',
      InoPersonaState.speaking: 'Transmitting…',
      InoPersonaState.acting: 'Executing…',
      InoPersonaState.happy: 'Locked & shipped!',
      InoPersonaState.sleeping: 'Low-power mode',
      InoPersonaState.error: 'Signal glitch!',
    },
  );

  static const MascotPersona ember = MascotPersona(
    id: MascotId.ember,
    displayName: 'Ember',
    species: 'Hearth Dragonet',
    tagline: 'Warm-hearted pocket dragon with a flickering flame tail.',
    accentColor: Color(0xFFF97316),
    secondaryColor: Color(0xFFFDE047),
    defaultTtsVoice: 'ember-warm-spark',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Sparks ready — let’s fire this up!',
    flavorLabels: {
      InoPersonaState.idle: 'Glowing warmly',
      InoPersonaState.listening: 'All sparks up…',
      InoPersonaState.thinking: 'Kindling ideas…',
      InoPersonaState.speaking: 'Sharing…',
      InoPersonaState.acting: 'Forging ahead…',
      InoPersonaState.happy: 'Blazingly done!',
      InoPersonaState.sleeping: 'Curled by embers…',
      InoPersonaState.error: 'Smoke check!',
    },
  );

  static const MascotPersona mochi = MascotPersona(
    id: MascotId.mochi,
    displayName: 'Mochi',
    species: 'Red Panda Spirit',
    tagline: 'Playful cinnamon red panda with an expressive striped tail.',
    accentColor: Color(0xFFEA580C),
    secondaryColor: Color(0xFFFDBA74),
    defaultTtsVoice: 'mochi-playful-mid',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Tail swishing — let’s make something fun!',
    flavorLabels: {
      InoPersonaState.idle: 'Hanging out',
      InoPersonaState.listening: 'Listening closely…',
      InoPersonaState.thinking: 'Tinkering…',
      InoPersonaState.speaking: 'Chatting…',
      InoPersonaState.acting: 'On it…',
      InoPersonaState.happy: 'Nailed it!',
      InoPersonaState.sleeping: 'Snoozing…',
      InoPersonaState.error: 'Whoa, check this',
    },
  );

  static const MascotPersona nyx = MascotPersona(
    id: MascotId.nyx,
    displayName: 'Nyx',
    species: 'Midnight Owl',
    tagline: 'Night-owl researcher and coder with glowing spectacles.',
    accentColor: Color(0xFF8B5CF6),
    secondaryColor: Color(0xFFC4B5FD),
    defaultTtsVoice: 'nyx-calm-deep',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Spectacles polished — what shall we uncover?',
    flavorLabels: {
      InoPersonaState.idle: 'Perching quietly',
      InoPersonaState.listening: 'Attentive…',
      InoPersonaState.thinking: 'Analyzing…',
      InoPersonaState.speaking: 'Explaining…',
      InoPersonaState.acting: 'Researching…',
      InoPersonaState.happy: 'Illuminating!',
      InoPersonaState.sleeping: 'Roosting…',
      InoPersonaState.error: 'Anomaly detected',
    },
  );

  static const MascotPersona pip = MascotPersona(
    id: MascotId.pip,
    displayName: 'Pip',
    species: 'Terrarium Sprout Spirit',
    tagline: 'Organic leafy companion built for calm deep focus.',
    accentColor: Color(0xFF10B981),
    secondaryColor: Color(0xFF6EE7B7),
    defaultTtsVoice: 'pip-gentle-light',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Deep breath — let’s grow something great.',
    flavorLabels: {
      InoPersonaState.idle: 'Rooted & calm',
      InoPersonaState.listening: 'Taking it in…',
      InoPersonaState.thinking: 'Sprouting ideas…',
      InoPersonaState.speaking: 'Sharing…',
      InoPersonaState.acting: 'Cultivating…',
      InoPersonaState.happy: 'In full bloom!',
      InoPersonaState.sleeping: 'Resting in shade…',
      InoPersonaState.error: 'Needs tending',
    },
  );

  static const MascotPersona bramble = MascotPersona(
    id: MascotId.bramble,
    displayName: 'Bramble',
    species: 'Woodland Hedgehog',
    tagline: 'Cozy forest hedgehog with mossy quills and a berry satchel.',
    accentColor: Color(0xFF65A30D),
    secondaryColor: Color(0xFFD97706),
    defaultTtsVoice: 'bramble-cozy-baritone',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Quills settled — let’s sort this out.',
    flavorLabels: {
      InoPersonaState.idle: 'Tucked in',
      InoPersonaState.listening: 'Listening close…',
      InoPersonaState.thinking: 'Foraging…',
      InoPersonaState.speaking: 'Sharing…',
      InoPersonaState.acting: 'Gathering…',
      InoPersonaState.happy: 'Nicely done!',
      InoPersonaState.sleeping: 'Curled in moss…',
      InoPersonaState.error: 'Prickly spot!',
    },
  );

  static const MascotPersona kumo = MascotPersona(
    id: MascotId.kumo,
    displayName: 'Kumo',
    species: 'Sky Whale Spirit',
    tagline: 'Serene drifting cloud-whale for calm, expansive thinking.',
    accentColor: Color(0xFF0EA5E9),
    secondaryColor: Color(0xFFBAE6FD),
    defaultTtsVoice: 'kumo-serene-air',
    neutralGreeting: 'Ready whenever you are.',
    flavorGreeting: 'Drifting by — where shall we sail?',
    flavorLabels: {
      InoPersonaState.idle: 'Floating calm',
      InoPersonaState.listening: 'Drifting near…',
      InoPersonaState.thinking: 'Mulling aloft…',
      InoPersonaState.speaking: 'Resonating…',
      InoPersonaState.acting: 'Gliding through…',
      InoPersonaState.happy: 'Smooth sailing!',
      InoPersonaState.sleeping: 'Resting in clouds…',
      InoPersonaState.error: 'Storm ahead',
    },
  );

  static const List<MascotPersona> all = [
    ino,
    sizzy,
    yasya,
    vex,
    ember,
    mochi,
    nyx,
    pip,
    bramble,
    kumo,
  ];

  static MascotPersona of(MascotId id) => switch (id) {
    MascotId.ino => ino,
    MascotId.sizzy => sizzy,
    MascotId.yasya => yasya,
    MascotId.vex => vex,
    MascotId.ember => ember,
    MascotId.mochi => mochi,
    MascotId.nyx => nyx,
    MascotId.pip => pip,
    MascotId.bramble => bramble,
    MascotId.kumo => kumo,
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
