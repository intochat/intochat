import 'living_mascot.dart';

/// Complete 100-state assistant catalog mapping every assistant state to its
/// base mascot expression ([InoPersonaState]), optional shared overlay marker
/// in [sharedOverlayAsset], looping behavior, and human-readable label.
enum MascotAssistantState {
  // 01 — Presence & Core
  idle(
    id: 'idle',
    baseExpression: InoPersonaState.idle,
    overlayMarker: null,
    loop: true,
    label: 'Idle',
  ),
  idleBlink(
    id: 'idle_blink',
    baseExpression: InoPersonaState.idle,
    overlayMarker: 'idle_blink',
    loop: false,
    label: 'Idle blink',
  ),
  idleLookAround(
    id: 'idle_look_around',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'idle_look_around',
    loop: false,
    label: 'Looking around',
  ),
  wakingUp(
    id: 'waking_up',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'waking_up',
    loop: false,
    label: 'Waking up',
  ),
  greeting(
    id: 'greeting',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'greeting',
    loop: false,
    label: 'Greeting',
  ),
  farewell(
    id: 'farewell',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'farewell',
    loop: false,
    label: 'Farewell',
  ),
  sleeping(
    id: 'sleeping',
    baseExpression: InoPersonaState.sleeping,
    overlayMarker: 'sleeping',
    loop: true,
    label: 'Sleeping',
  ),
  deepSleep(
    id: 'deep_sleep',
    baseExpression: InoPersonaState.sleeping,
    overlayMarker: 'deep_sleep',
    loop: true,
    label: 'Deep sleep',
  ),
  doNotDisturb(
    id: 'do_not_disturb',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'do_not_disturb',
    loop: true,
    label: 'Do not disturb',
  ),
  offline(
    id: 'offline',
    baseExpression: InoPersonaState.sleeping,
    overlayMarker: 'offline',
    loop: true,
    label: 'Offline',
  ),

  // 02 — Voice & Calls
  listening(
    id: 'listening',
    baseExpression: InoPersonaState.listening,
    overlayMarker: 'listening',
    loop: true,
    label: 'Listening',
  ),
  listeningIntent(
    id: 'listening_intent',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'listening_intent',
    loop: true,
    label: 'Listening closely',
  ),
  speaking(
    id: 'speaking',
    baseExpression: InoPersonaState.speaking,
    overlayMarker: 'speaking',
    loop: true,
    label: 'Speaking',
  ),
  whispering(
    id: 'whispering',
    baseExpression: InoPersonaState.idle,
    overlayMarker: 'whispering',
    loop: true,
    label: 'Whispering',
  ),
  callingOutgoing(
    id: 'calling_outgoing',
    baseExpression: InoPersonaState.listening,
    overlayMarker: 'calling_outgoing',
    loop: true,
    label: 'Calling',
  ),
  callingIncoming(
    id: 'calling_incoming',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'calling_incoming',
    loop: true,
    label: 'Incoming call',
  ),
  inCall(
    id: 'in_call',
    baseExpression: InoPersonaState.speaking,
    overlayMarker: 'in_call',
    loop: true,
    label: 'In call',
  ),
  callMuted(
    id: 'call_muted',
    baseExpression: InoPersonaState.idle,
    overlayMarker: 'call_muted',
    loop: true,
    label: 'Call muted',
  ),
  transcribing(
    id: 'transcribing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'transcribing',
    loop: true,
    label: 'Transcribing',
  ),
  voiceCalibrating(
    id: 'voice_calibrating',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'voice_calibrating',
    loop: true,
    label: 'Calibrating voice',
  ),

  // 03 — Thinking & Reasoning
  thinking(
    id: 'thinking',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'thinking',
    loop: true,
    label: 'Thinking',
  ),
  deepThinking(
    id: 'deep_thinking',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'deep_thinking',
    loop: true,
    label: 'Deep thinking',
  ),
  brainstorming(
    id: 'brainstorming',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'brainstorming',
    loop: true,
    label: 'Brainstorming',
  ),
  planning(
    id: 'planning',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'planning',
    loop: true,
    label: 'Planning',
  ),
  comparing(
    id: 'comparing',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'comparing',
    loop: true,
    label: 'Comparing',
  ),
  verifying(
    id: 'verifying',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'verifying',
    loop: true,
    label: 'Verifying',
  ),
  debating(
    id: 'debating',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'debating',
    loop: true,
    label: 'Debating',
  ),
  synthesizing(
    id: 'synthesizing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'synthesizing',
    loop: true,
    label: 'Synthesizing',
  ),
  eureka(
    id: 'eureka',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'eureka',
    loop: false,
    label: 'Eureka',
  ),
  uncertain(
    id: 'uncertain',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'uncertain',
    loop: true,
    label: 'Uncertain',
  ),

  // 04 — Search & Knowledge
  searchingLocal(
    id: 'searching_local',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'searching_local',
    loop: true,
    label: 'Searching locally',
  ),
  searchingOnline(
    id: 'searching_online',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'searching_online',
    loop: true,
    label: 'Searching online',
  ),
  browsingWeb(
    id: 'browsing_web',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'browsing_web',
    loop: true,
    label: 'Browsing web',
  ),
  readingDoc(
    id: 'reading_doc',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'reading_doc',
    loop: true,
    label: 'Reading document',
  ),
  scanningPdf(
    id: 'scanning_pdf',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'scanning_pdf',
    loop: true,
    label: 'Scanning PDF',
  ),
  indexing(
    id: 'indexing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'indexing',
    loop: true,
    label: 'Indexing',
  ),
  bookmarking(
    id: 'bookmarking',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'bookmarking',
    loop: false,
    label: 'Bookmarking',
  ),
  factChecking(
    id: 'fact_checking',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'fact_checking',
    loop: true,
    label: 'Fact-checking',
  ),
  translating(
    id: 'translating',
    baseExpression: InoPersonaState.speaking,
    overlayMarker: 'translating',
    loop: true,
    label: 'Translating',
  ),
  summarizing(
    id: 'summarizing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'summarizing',
    loop: true,
    label: 'Summarizing',
  ),

  // 05 — Computing & Coding
  computing(
    id: 'computing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'computing',
    loop: true,
    label: 'Computing',
  ),
  calculating(
    id: 'calculating',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'calculating',
    loop: true,
    label: 'Calculating',
  ),
  coding(
    id: 'coding',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'coding',
    loop: true,
    label: 'Coding',
  ),
  debugging(
    id: 'debugging',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'debugging',
    loop: true,
    label: 'Debugging',
  ),
  compiling(
    id: 'compiling',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'compiling',
    loop: true,
    label: 'Compiling',
  ),
  testing(
    id: 'testing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'testing',
    loop: true,
    label: 'Testing',
  ),
  deploying(
    id: 'deploying',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'deploying',
    loop: true,
    label: 'Deploying',
  ),
  gitSyncing(
    id: 'git_syncing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'git_syncing',
    loop: true,
    label: 'Syncing Git',
  ),
  terminalRunning(
    id: 'terminal_running',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'terminal_running',
    loop: true,
    label: 'Running terminal',
  ),
  optimizing(
    id: 'optimizing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'optimizing',
    loop: true,
    label: 'Optimizing',
  ),

  // 06 — OS & Automation
  acting(
    id: 'acting',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'acting',
    loop: true,
    label: 'Acting',
  ),
  clickingUi(
    id: 'clicking_ui',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'clicking_ui',
    loop: true,
    label: 'Clicking UI',
  ),
  typingAuto(
    id: 'typing_auto',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'typing_auto',
    loop: true,
    label: 'Typing',
  ),
  scheduling(
    id: 'scheduling',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'scheduling',
    loop: true,
    label: 'Scheduling',
  ),
  reminding(
    id: 'reminding',
    baseExpression: InoPersonaState.listening,
    overlayMarker: 'reminding',
    loop: false,
    label: 'Reminding',
  ),
  syncingCloud(
    id: 'syncing_cloud',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'syncing_cloud',
    loop: true,
    label: 'Syncing cloud',
  ),
  downloading(
    id: 'downloading',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'downloading',
    loop: true,
    label: 'Downloading',
  ),
  uploading(
    id: 'uploading',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'uploading',
    loop: true,
    label: 'Uploading',
  ),
  updatingOs(
    id: 'updating_os',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'updating_os',
    loop: true,
    label: 'Updating OS',
  ),
  installingPlugin(
    id: 'installing_plugin',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'installing_plugin',
    loop: true,
    label: 'Installing plugin',
  ),

  // 07 — Creative & Media
  drawing(
    id: 'drawing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'drawing',
    loop: true,
    label: 'Drawing',
  ),
  designing(
    id: 'designing',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'designing',
    loop: true,
    label: 'Designing',
  ),
  animating(
    id: 'animating',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'animating',
    loop: true,
    label: 'Animating',
  ),
  rendering3d(
    id: 'rendering_3d',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'rendering_3d',
    loop: true,
    label: 'Rendering 3D',
  ),
  editingVideo(
    id: 'editing_video',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'editing_video',
    loop: true,
    label: 'Editing video',
  ),
  composingAudio(
    id: 'composing_audio',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'composing_audio',
    loop: true,
    label: 'Composing audio',
  ),
  takingScreenshot(
    id: 'taking_screenshot',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'taking_screenshot',
    loop: false,
    label: 'Taking screenshot',
  ),
  generatingImage(
    id: 'generating_image',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'generating_image',
    loop: true,
    label: 'Generating image',
  ),
  presenting(
    id: 'presenting',
    baseExpression: InoPersonaState.speaking,
    overlayMarker: 'presenting',
    loop: true,
    label: 'Presenting',
  ),
  curating(
    id: 'curating',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'curating',
    loop: true,
    label: 'Curating',
  ),

  // 08 — Comms & Collaboration
  draftingEmail(
    id: 'drafting_email',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'drafting_email',
    loop: true,
    label: 'Drafting email',
  ),
  sendingMessage(
    id: 'sending_message',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'sending_message',
    loop: false,
    label: 'Sending message',
  ),
  newNotification(
    id: 'new_notification',
    baseExpression: InoPersonaState.listening,
    overlayMarker: 'new_notification',
    loop: false,
    label: 'New notification',
  ),
  inboxZero(
    id: 'inbox_zero',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'inbox_zero',
    loop: false,
    label: 'Inbox zero',
  ),
  meetingPrep(
    id: 'meeting_prep',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'meeting_prep',
    loop: true,
    label: 'Preparing meeting',
  ),
  takingNotes(
    id: 'taking_notes',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'taking_notes',
    loop: true,
    label: 'Taking notes',
  ),
  sharingFile(
    id: 'sharing_file',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'sharing_file',
    loop: false,
    label: 'Sharing file',
  ),
  waitingReply(
    id: 'waiting_reply',
    baseExpression: InoPersonaState.idle,
    overlayMarker: 'waiting_reply',
    loop: true,
    label: 'Waiting for reply',
  ),
  collaborating(
    id: 'collaborating',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'collaborating',
    loop: true,
    label: 'Collaborating',
  ),
  celebratingTeam(
    id: 'celebrating_team',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'celebrating_team',
    loop: false,
    label: 'Celebrating team',
  ),

  // 09 — Security, Vault & Health
  lockingVault(
    id: 'locking_vault',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'locking_vault',
    loop: false,
    label: 'Locking vault',
  ),
  unlockingVault(
    id: 'unlocking_vault',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'unlocking_vault',
    loop: false,
    label: 'Unlocking vault',
  ),
  encrypting(
    id: 'encrypting',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'encrypting',
    loop: true,
    label: 'Encrypting',
  ),
  scanningSecurity(
    id: 'scanning_security',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'scanning_security',
    loop: true,
    label: 'Scanning security',
  ),
  permissionRequest(
    id: 'permission_request',
    baseExpression: InoPersonaState.listening,
    overlayMarker: 'permission_request',
    loop: true,
    label: 'Permission request',
  ),
  privacyShield(
    id: 'privacy_shield',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'privacy_shield',
    loop: true,
    label: 'Privacy shield',
  ),
  warning(
    id: 'warning',
    baseExpression: InoPersonaState.listening,
    overlayMarker: 'warning',
    loop: true,
    label: 'Warning',
  ),
  error(
    id: 'error',
    baseExpression: InoPersonaState.error,
    overlayMarker: 'error',
    loop: false,
    label: 'Error',
  ),
  recovering(
    id: 'recovering',
    baseExpression: InoPersonaState.acting,
    overlayMarker: 'recovering',
    loop: true,
    label: 'Recovering',
  ),
  rateLimited(
    id: 'rate_limited',
    baseExpression: InoPersonaState.sleeping,
    overlayMarker: 'rate_limited',
    loop: true,
    label: 'Rate limited',
  ),

  // 10 — Emotions & Pointer Reactions
  happy(
    id: 'happy',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'happy',
    loop: false,
    label: 'Happy',
  ),
  proud(
    id: 'proud',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'proud',
    loop: false,
    label: 'Proud',
  ),
  curiousPeek(
    id: 'curious_peek',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'curious_peek',
    loop: true,
    label: 'Curious peek',
  ),
  hoverExcited(
    id: 'hover_excited',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'hover_excited',
    loop: true,
    label: 'Excited',
  ),
  tapBounce(
    id: 'tap_bounce',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'tap_bounce',
    loop: false,
    label: 'Tap bounce',
  ),
  pettedPurr(
    id: 'petted_purr',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'petted_purr',
    loop: true,
    label: 'Purring',
  ),
  draggedDangle(
    id: 'dragged_dangle',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'dragged_dangle',
    loop: true,
    label: 'Dangling',
  ),
  dizzyShake(
    id: 'dizzy_shake',
    baseExpression: InoPersonaState.thinking,
    overlayMarker: 'dizzy_shake',
    loop: false,
    label: 'Dizzy',
  ),
  shyHide(
    id: 'shy_hide',
    baseExpression: InoPersonaState.idle,
    overlayMarker: 'shy_hide',
    loop: true,
    label: 'Shy',
  ),
  applauding(
    id: 'applauding',
    baseExpression: InoPersonaState.happy,
    overlayMarker: 'applauding',
    loop: false,
    label: 'Applauding',
  );

  const MascotAssistantState({
    required this.id,
    required this.baseExpression,
    required this.overlayMarker,
    required this.loop,
    required this.label,
  });

  /// Shared dotLottie asset containing all named overlay markers.
  static const String sharedOverlayAsset =
      'assets/lottie/mascots/shared/state_overlays.lottie';

  /// Canonical catalog identifier matching `states.catalog.json`.
  final String id;

  /// Base mascot expression played on the mascot character layer.
  final InoPersonaState baseExpression;

  /// Named composition marker in [sharedOverlayAsset], or `null` when no
  /// overlay prop/aura should be rendered.
  final String? overlayMarker;

  /// Whether the overlay animation loops (`true`) or plays once (`false`).
  final bool loop;

  /// Human-readable status label for tooltips, accessibility, and HUD badges.
  final String label;

  static final Map<String, MascotAssistantState> _byId = {
    for (final state in MascotAssistantState.values) state.id: state,
  };

  /// Looks up a [MascotAssistantState] by its canonical catalog [id].
  static MascotAssistantState? fromId(String id) => _byId[id];
}
