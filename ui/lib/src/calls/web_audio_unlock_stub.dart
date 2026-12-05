/// No-op on native platforms (desktop/mobile do not require Web autoplay gestures).
void primeWebAudioFromUserGesture() {}

/// Always reports playback unlocked on native desktop/mobile platforms.
Future<bool> unlockWebAudioPlayback() async => true;
