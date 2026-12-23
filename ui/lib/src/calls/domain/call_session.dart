import 'package:flutter/foundation.dart';

import 'call_state.dart';

abstract interface class CallSession {
  ValueListenable<CallState> get state;
  bool get isDisposed;

  Future<void> toggleMic();
  Future<void> toggleSpeakerMute();
  Future<void> toggleCamera();
  Future<void> toggleScreenShare({String? sourceId, bool captureAudio = true});
  Future<void> interruptAssistant();
  Future<void> summonIno();
  void clearError();
  Future<void> disconnect();
  void dispose();
}
