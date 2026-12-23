import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../primitives/primitives.dart';
import 'core/node_parsers.dart';
import '../media/audio_out.dart';
import '../media/mic_stream.dart';
import '../media/talk_socket.dart';
import '../composition/shell_activation.dart';
import '../core/neuron_method_caller.dart';
part 'node_context_gate.dart';

typedef NeuronSignalWatcher = Stream<Map<String, dynamic>> Function(
  String contract,
  String key,
  String signal,
);

typedef NeuronLoader = Future<UiNodePayload> Function(String kind, String name);

typedef NeuronAction = Future<Object?> Function(UiAction action);

typedef SecretStore = Future<String> Function(
  String name,
  String label,
  String value,
);

typedef VoiceTranscriber = Future<String> Function(
  Uint8List audio,
  String fileName,
);

typedef VoiceTalker = Future<TalkSocket> Function(String conversation);

typedef VoiceSpeaker = Future<Uint8List> Function(String text);

typedef AttachmentFetcher = Future<Uint8List> Function(String url);

typedef AttachmentUploader = Future<AttachmentNode> Function(
  Uint8List bytes,
  String fileName, {
  required String mediaType,
  bool isVoiceNote,
  int? durationMs,
});

typedef MultimodalSubmitter = Future<void> Function(
  String text,
  List<AttachmentNode> attachments,
);

class NeuronEventQueue extends ChangeNotifier {
  Future<void> _tail = Future.value();
  int version = 0, pending = 0;
  bool _disposed = false;
  Future<void> flush() => _tail;
  Future<T> dispatch<T>(Future<T> Function(UiAction) send, UiAction action) {
    version++;
    pending++;
    final operation = _tail.then((_) => send(action));
    _tail = operation.then<void>((_) {}).catchError((Object _) {});
    return operation.whenComplete(() {
      pending--;
      version++;
      if (!_disposed && pending == 0) notifyListeners();
    });
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}

enum ActivationOutcome { accepted, refused }

@immutable
class NodeContext {
  const NodeContext({
    required this.view,
    this.generation = 0,
    this.send,
    this.load,
    this.reload,
    this.watch,
    this.watchSignal,
    this.callNeuron,
    this.sendSignal,
    this.askSignal,
    this.onActivate,
    this.knowsApp,
    this.reference,
    this.events,
    this.confirmation = false,
    this.enabled = true,
    this.depth = 0,
    this.childDepth = 0,
    this.childAncestors = const {},
    this.actNeuron,
    this.childPath = '',
    this.transcribe,
    this.talk,
    this.speak,
    this.fetchAttachment,
    this.uploadAttachment,
    this.sendWithAttachments,
    this.storeSecret,
    this.createAudioOut,
    this.createMicStream,
    this.childProps = const {},
  });

  final String view;

  final int generation;

  final NeuronAction? send;
  final NeuronLoader? load;

  final Future<void> Function()? reload;

  final Stream<void> Function(String kind, String name)? watch;

  final NeuronSignalWatcher? watchSignal;

  final NeuronMethodCaller? callNeuron;

  final BrainSignalSender? sendSignal;

  final BrainSignalAsker? askSignal;

  final ValueChanged<ShellActivation>? onActivate;

  final bool Function(String app)? knowsApp;

  final Widget? Function(String kind, String name, Map<String, dynamic> props)?
  reference;

  final NeuronEventQueue? events;

  final bool confirmation;
  final bool enabled;
  final int depth;

  final int childDepth;

  final Set<String> childAncestors;

  final String? actNeuron;

  final String childPath;

  final VoiceTranscriber? transcribe;

  final VoiceTalker? talk;

  final VoiceSpeaker? speak;

  final AttachmentFetcher? fetchAttachment;

  final AttachmentUploader? uploadAttachment;

  final MultimodalSubmitter? sendWithAttachments;

  final SecretStore? storeSecret;

  final AudioOut Function()? createAudioOut;

  final MicStream Function()? createMicStream;

  final Map<String, dynamic> childProps;

  bool get interactive => enabled && send != null;

  NodeContext deeper() => NodeContext(
    view: view,
    generation: generation,
    send: send,
    load: load,
    reload: reload,
    watch: watch,
    watchSignal: watchSignal,
    callNeuron: callNeuron,
    sendSignal: sendSignal,
    askSignal: askSignal,
    onActivate: onActivate,
    knowsApp: knowsApp,
    reference: reference,
    events: events,
    confirmation: confirmation,
    enabled: enabled,
    depth: depth + 1,
    childDepth: childDepth,
    childAncestors: childAncestors,
    actNeuron: actNeuron,
    childPath: childPath,
    transcribe: transcribe,
    talk: talk,
    speak: speak,
    fetchAttachment: fetchAttachment,
    uploadAttachment: uploadAttachment,
    sendWithAttachments: sendWithAttachments,
    storeSecret: storeSecret,
    createAudioOut: createAudioOut,
    createMicStream: createMicStream,
  );

  String get scope {
    final apps = view.indexOf('/apps/');
    if (apps > 0) return view.substring(0, apps);
    final last = view.lastIndexOf('/');
    return last > 0 ? view.substring(0, last) : view;
  }

  Future<Object?> _send(UiAction action) {
    final send = this.send;
    if (send == null) return Future.value();
    final queue = events;
    return queue == null ? send(action) : queue.dispatch(send, action);
  }

  String get neuron =>
      actNeuron ??
      (view.endsWith('/view') ? view.substring(0, view.length - 5) : view);

  String actTarget(String address) {
    if (address.startsWith('/')) {
      final rootRelative = address.substring(1);
      return rootRelative.isEmpty ? '.' : rootRelative;
    }
    if (childPath.isEmpty) return address;
    if (const {'.', './'}.contains(address)) return childPath;
    final key = address.startsWith('./') ? address.substring(2) : address;
    return '$childPath/$key';
  }

  Future<ActivationOutcome> act(
    String address,
    String signal,
    Object? args, {
    String? value,
    BuildContext? context,
  }) async {
    if (!interactive) return ActivationOutcome.refused;
    try {
      await _send(
        ActAction(
          neuron: neuron,
          target: actTarget(address),
          signal: signal,
          args: args,
          value: value,
        ),
      );
    } on UiRequestException {
      return ActivationOutcome.refused;
    } on StateError {
      return ActivationOutcome.refused;
    }
    return ActivationOutcome.accepted;
  }

  Future<void> resolve(String planId, {required bool approve}) async {
    if (!interactive) return;
    await _send(ConfirmationAction(planId: planId, approve: approve));
  }

  Future<bool> perform(IntentNode intent, {BuildContext? context}) async {
    final action = IntentGate.check(intent, knowsApp: knowsApp);
    if (action == null) return false;
    if (intent.intentKind == IntentKind.copy) {
      final text = intent.arg ?? '';
      try {
        await Clipboard.setData(ClipboardData(text: text));
        if (context != null && context.mounted) {
          showKitToast(
            context,
            Uri.tryParse(text)?.hasScheme == true ? 'Link copied.' : 'Copied.',
          );
        }
        return true;
      } catch (_) {
        if (context != null && context.mounted) {
          showKitToast(context, 'Could not copy.', tone: UiTone.error);
        }
        return false;
      }
    }
    final activation = ShellActivation.tryFromWireMap(action);
    if (activation == null) return false;
    onActivate?.call(activation);
    return onActivate != null;
  }

  static IntentKind? intentKindOf(Object? value) => parseIntentKind(value);
}
