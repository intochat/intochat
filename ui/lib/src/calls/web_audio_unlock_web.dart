import 'dart:async';
import 'dart:js_interop';

import 'package:web/web.dart' as web;

web.AudioContext? _sharedAudioContext;

web.AudioContext? _ensureAudioContext() {
  try {
    return _sharedAudioContext ??= web.AudioContext();
  } catch (_) {
    return null;
  }
}

void primeWebAudioFromUserGesture() {
  final ctx = _ensureAudioContext();
  if (ctx != null && ctx.state != 'running') {
    try {
      unawaited(ctx.resume().toDart.then<void>((_) {}, onError: (Object _) {}));
    } catch (_) {
    }
  }
  unawaited(_playLiveKitAudioElements());
}

Future<bool> unlockWebAudioPlayback() async {
  var unlocked = false;
  final ctx = _ensureAudioContext();
  if (ctx != null) {
    try {
      if (ctx.state != 'running') {
        await ctx.resume().toDart;
      }
      unlocked = ctx.state == 'running';
    } catch (_) {
      unlocked = false;
    }
  }

  final elementsPlayed = await _playLiveKitAudioElements();
  return unlocked || elementsPlayed;
}

Future<bool> _playLiveKitAudioElements() async {
  final container = web.document.getElementById('livekit_audio_container');
  if (container == null) return false;
  final nodes = container.querySelectorAll('audio');
  if (nodes.length == 0) return false;
  var anyPlayed = false;
  for (var i = 0; i < nodes.length; i++) {
    final node = nodes.item(i);
    if (node != null && node.instanceOfString('HTMLAudioElement')) {
      final audio = node as web.HTMLAudioElement;
      try {
        await audio.play().toDart;
        anyPlayed = true;
      } catch (_) {
      }
    }
  }
  return anyPlayed;
}
