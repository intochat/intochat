part of 'living_mascot.dart';

enum InoPersonaState {
  idle,
  listening,
  thinking,
  speaking,
  acting,
  happy,
  sleeping,
  error;

  static InoPersonaState fromPresence(PresenceState state) => switch (state) {
    PresenceState.idle => InoPersonaState.idle,
    PresenceState.paused => InoPersonaState.sleeping,
    PresenceState.listening => InoPersonaState.listening,
    PresenceState.searching => InoPersonaState.thinking,
    PresenceState.waiting => InoPersonaState.speaking,
    PresenceState.working => InoPersonaState.acting,
    PresenceState.attention ||
    PresenceState.disconnected => InoPersonaState.error,
  };
}

class InoPersonaController extends ChangeNotifier {
  InoPersonaController({
    InoPersonaState initialState = InoPersonaState.idle,
    double initialAudioLevel = 0.0,
    MascotId initialMascot = MascotId.ino,
    bool initialMatchPersonalityFlavor = true,
  }) : _personaState = initialState,
       _audioLevel = initialAudioLevel.clamp(0.0, 1.0),
       _mascot = initialMascot,
       _matchPersonalityFlavor = initialMatchPersonalityFlavor;

  InoPersonaState _personaState;
  double _audioLevel;
  MascotId _mascot;
  bool _matchPersonalityFlavor;
  bool _hovered = false;
  bool _pressed = false;

  InoPersonaState get personaState => _personaState;
  double get audioLevel => _audioLevel;
  MascotId get mascot => _mascot;
  bool get matchPersonalityFlavor => _matchPersonalityFlavor;
  bool get hovered => _hovered;
  bool get pressed => _pressed;

  void setState(InoPersonaState next) {
    if (_personaState == next) return;
    _personaState = next;
    notifyListeners();
  }

  void setAudioLevel(double level) {
    final clamped = level.clamp(0.0, 1.0);
    if ((_audioLevel - clamped).abs() < 0.005) return;
    _audioLevel = clamped;
    notifyListeners();
  }

  void setMascot(MascotId next) {
    if (_mascot == next) return;
    _mascot = next;
    notifyListeners();
  }

  void setMatchPersonalityFlavor(bool enabled) {
    if (_matchPersonalityFlavor == enabled) return;
    _matchPersonalityFlavor = enabled;
    notifyListeners();
  }

  void setInteraction({bool? hovered, bool? pressed}) {
    final nextHover = hovered ?? _hovered;
    final nextPress = pressed ?? _pressed;
    if (nextHover == _hovered && nextPress == _pressed) return;
    _hovered = nextHover;
    _pressed = nextPress;
    notifyListeners();
  }
}

