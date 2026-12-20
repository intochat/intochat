import 'living_mascot.dart';

part 'mascot_state_catalog_a.dart';
part 'mascot_state_catalog_b.dart';
part 'mascot_state_catalog_c.dart';

final class _MascotStateMeta {
  const _MascotStateMeta({
    required this.id,
    required this.baseExpression,
    required this.overlayMarker,
    required this.loop,
    required this.label,
  });
  final String id;
  final InoPersonaState baseExpression;
  final String? overlayMarker;
  final bool loop;
  final String label;
}

final Map<MascotAssistantState, _MascotStateMeta> _mascotStateMeta = {
  ..._mascotStateMetaA,
  ..._mascotStateMetaB,
  ..._mascotStateMetaC,
};

enum MascotAssistantState {
  idle,
  idleBlink,
  idleLookAround,
  wakingUp,
  greeting,
  farewell,
  sleeping,
  deepSleep,
  doNotDisturb,
  offline,
  listening,
  listeningIntent,
  speaking,
  whispering,
  callingOutgoing,
  callingIncoming,
  inCall,
  callMuted,
  transcribing,
  voiceCalibrating,
  thinking,
  deepThinking,
  brainstorming,
  planning,
  comparing,
  verifying,
  debating,
  synthesizing,
  eureka,
  uncertain,
  searchingLocal,
  searchingOnline,
  browsingWeb,
  readingDoc,
  scanningPdf,
  indexing,
  bookmarking,
  factChecking,
  translating,
  summarizing,
  computing,
  calculating,
  coding,
  debugging,
  compiling,
  testing,
  deploying,
  gitSyncing,
  terminalRunning,
  optimizing,
  acting,
  clickingUi,
  typingAuto,
  scheduling,
  reminding,
  syncingCloud,
  downloading,
  uploading,
  updatingOs,
  installingPlugin,
  drawing,
  designing,
  animating,
  rendering3d,
  editingVideo,
  composingAudio,
  takingScreenshot,
  generatingImage,
  presenting,
  curating,
  draftingEmail,
  sendingMessage,
  newNotification,
  inboxZero,
  meetingPrep,
  takingNotes,
  sharingFile,
  waitingReply,
  collaborating,
  celebratingTeam,
  lockingVault,
  unlockingVault,
  encrypting,
  scanningSecurity,
  permissionRequest,
  privacyShield,
  warning,
  error,
  recovering,
  rateLimited,
  happy,
  proud,
  curiousPeek,
  hoverExcited,
  tapBounce,
  pettedPurr,
  draggedDangle,
  dizzyShake,
  shyHide,
  applauding;

  static const String sharedOverlayAsset =
      'assets/lottie/mascots/shared/state_overlays.lottie';

  _MascotStateMeta get _meta => _mascotStateMeta[this]!;
  String get id => _meta.id;
  InoPersonaState get baseExpression => _meta.baseExpression;
  String? get overlayMarker => _meta.overlayMarker;
  bool get loop => _meta.loop;
  String get label => _meta.label;

  static final Map<String, MascotAssistantState> _byId = {
    for (final s in values) s.id: s,
  };

  static MascotAssistantState? fromId(String id) => _byId[id];
}
