import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/host/companion/companion_mascot_widget.dart';
import 'package:intochat_os_flutter_shell/host/companion/host_tray_and_orb_controller.dart';
import 'package:intochat_os_flutter_shell/host/companion/host_voice_action_bridge.dart';
import 'package:intochat_os_flutter_shell/host/host_chat_first_shell.dart';
import 'package:intochat_os_flutter_shell/host/windowing/host_window_manager.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_session_controller.dart';
import 'package:intochat_os_flutter_shell/src/widgets/ino/ino_orb_v2.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/shell_activation_router.dart';

class _FakeChatClient extends Fake implements ChatWorkspaceClient {
  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async =>
      const ChatShelfDto();

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => const Stream.empty();

  @override
  Future<void> markRead(String threadId, int revision) async {}

  @override
  Future<void> heartbeatPresence(String threadId) async {}
}

class _FakeHostWindowBackend implements HostWindowBackend {
  final List<String> openedApps = <String>[];

  @override
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  }) async {
    openedApps.add(appId);
    return true;
  }

  @override
  Future<bool> focusNativeWindow(String appId) async =>
      openedApps.contains(appId);

  @override
  Future<void> closeNativeWindow(String appId) async {
    openedApps.remove(appId);
  }
}

class _FakeCallSessionController extends Fake
    with ChangeNotifier
    implements CallSessionController {
  bool _connected = false;
  CallAgentPhase _phase = CallAgentPhase.waiting;
  double _localLevel = 0.0;
  double _remoteLevel = 0.0;
  List<CallToolActivity> _tools = const <CallToolActivity>[];

  void emit({
    bool? connected,
    CallAgentPhase? phase,
    double? localLevel,
    double? remoteLevel,
    List<CallToolActivity>? tools,
  }) {
    if (connected != null) _connected = connected;
    if (phase != null) _phase = phase;
    if (localLevel != null) _localLevel = localLevel;
    if (remoteLevel != null) _remoteLevel = remoteLevel;
    if (tools != null) _tools = tools;
    notifyListeners();
  }

  Future<void> connect() async {
    _connected = true;
    _phase = CallAgentPhase.listening;
    notifyListeners();
  }

  @override
  Future<void> disconnect() async {
    _connected = false;
    _phase = CallAgentPhase.waiting;
    notifyListeners();
  }

  @override
  bool get isConnected => _connected;
  @override
  bool get isConnecting => false;
  @override
  double get localAudioLevel => _localLevel;
  @override
  double get remoteAudioLevel => _remoteLevel;
  @override
  CallAgentPhase get inoPhase => _phase;
  @override
  List<CallToolActivity> get activeTools => _tools;
}

Widget _wrapUi(Widget child) {
  return MaterialApp(
    theme: UiTheme.light(null),
    home: Scaffold(body: Center(child: child)),
  );
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  testWidgets(
    'CompanionMascotWidget renders 148x164 pill, opacity, and badge',
    (tester) async {
      var chatTapped = false;
      var voiceTapped = false;
      var dragStarted = false;
      String? submittedPrompt;
      final resizedTo = <Size>[];

      await tester.pumpWidget(
        _wrapUi(
          CompanionMascotWidget(
            mascotId: 'ino',
            stateName: 'idle',
            onOpenChat: () => chatTapped = true,
            onStartVoice: () => voiceTapped = true,
            onStartDrag: () => dragStarted = true,
            onSubmitPrompt: (p) => submittedPrompt = p,
            onResizeWindow: resizedTo.add,
          ),
        ),
      );

      final size = tester.getSize(
        find.byKey(const ValueKey('companion-mascot-root')),
      );
      expect(size, kCompanionMascotSize);

      final restOpacity = tester.widget<AnimatedOpacity>(
        find.byKey(const ValueKey('companion-pill-opacity')),
      );
      expect(restOpacity.opacity, closeTo(0.72, 0.001));

      await tester.tap(find.byKey(const ValueKey('ino-companion-orb-button')));
      await tester.tap(find.byKey(const ValueKey('companion-pill-voice')));
      expect(chatTapped, isTrue);
      expect(voiceTapped, isTrue);

      await tester.drag(
        find.byKey(const ValueKey('companion-mascot-drag-handle')),
        const Offset(24, 0),
      );
      expect(dragStarted, isTrue);

      // Clicking [✎] expands inline prompt bar and resizes to 340x176.
      await tester.tap(find.byKey(const ValueKey('companion-pill-chat')));
      await tester.pump();
      expect(
        find.byKey(const ValueKey('companion-inline-prompt-input')),
        findsOneWidget,
      );
      expect(resizedTo.last, kCompanionMascotExpandedSize);

      // Submitting prompt sends text and collapses back to 148x164.
      await tester.enterText(
        find.byKey(const ValueKey('companion-inline-prompt-input')),
        'Summarize my notes',
      );
      await tester.testTextInput.receiveAction(TextInputAction.send);
      await tester.pump();
      expect(submittedPrompt, 'Summarize my notes');
      expect(resizedTo.last, kCompanionMascotSize);

      await tester.pumpWidget(
        _wrapUi(
          const CompanionMascotWidget(
            mascotId: 'sizzy',
            stateName: 'acting',
            activeToolLabel: 'Opening FigCraft…',
          ),
        ),
      );

      final activeOpacity = tester.widget<AnimatedOpacity>(
        find.byKey(const ValueKey('companion-pill-opacity')),
      );
      expect(activeOpacity.opacity, 1.0);
      expect(find.text('Opening FigCraft…'), findsOneWidget);
    },
  );

  testWidgets(
    'CompanionMascotWidget supports drag edge-snap and context menu',
    (tester) async {
      String? switchedMascot;
      Offset? snappedOffset;

      await tester.pumpWidget(
        _wrapUi(
          CompanionMascotWidget(
            onSwitchMascot: (id) => switchedMascot = id,
            onSnapToEdge: (offset) => snappedOffset = offset,
          ),
        ),
      );

      await tester.drag(
        find.byKey(const ValueKey('companion-mascot-root')),
        const Offset(40, 12),
      );
      await tester.pumpAndSettle();
      expect(snappedOffset, isNotNull);

      final center = tester.getCenter(
        find.byKey(const ValueKey('companion-mascot-root')),
      );
      await tester.tapAt(center, buttons: kSecondaryMouseButton);
      await tester.pumpAndSettle();

      expect(find.text('Switch Mascot: Sizzy'), findsOneWidget);
      expect(find.text('Sleep'), findsOneWidget);
      expect(find.text('Hide to Tray'), findsOneWidget);
      expect(find.text('Settings'), findsOneWidget);

      await tester.tap(find.text('Switch Mascot: Sizzy'));
      await tester.pumpAndSettle();
      expect(switchedMascot, 'sizzy');
    },
  );

  test('HostVoiceActionBridge drives listening -> thinking -> acting(FigCraft) -> happy', () async {
    const channel = MethodChannel('intochat.os/host_shell_test_voice');
    final recordedCalls = <MethodCall>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (call) async {
          recordedCalls.add(call);
          return null;
        });
    addTearDown(() {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, null);
    });

    final tray = HostTrayAndOrbController(channel: channel);
    final backend = _FakeHostWindowBackend();
    final windowManager = HostWindowManager(backend: backend);
    final fakeSession = _FakeCallSessionController();
    final bridge = HostVoiceActionBridge(
      trayController: tray,
      windowManager: windowManager,
      happyDuration: const Duration(milliseconds: 20),
      sessionFactory: ({mascotId}) async {
        await fakeSession.connect();
        return fakeSession;
      },
    );
    addTearDown(() {
      bridge.dispose();
      windowManager.dispose();
      tray.dispose();
      fakeSession.dispose();
    });

    await bridge.startVoiceSession(mascotId: 'yasya');
    expect(tray.mascotId, 'yasya');
    expect(bridge.stateName, 'listening');

    fakeSession.emit(phase: CallAgentPhase.thinking);
    expect(bridge.stateName, 'thinking');

    fakeSession.emit(
      phase: CallAgentPhase.thinking,
      tools: const <CallToolActivity>[
        CallToolActivity(
          callId: 'tool-1',
          name: 'figcraft.open_canvas',
          status: 'running',
          label: 'Opening FigCraft…',
        ),
      ],
    );
    expect(bridge.stateName, 'acting');
    expect(bridge.activeToolLabel, 'Opening FigCraft…');
    expect(backend.openedApps, contains('figcraft'));

    fakeSession.emit(
      phase: CallAgentPhase.listening,
      tools: const <CallToolActivity>[
        CallToolActivity(
          callId: 'tool-1',
          name: 'figcraft.open_canvas',
          status: 'completed',
          label: 'Opening FigCraft…',
        ),
      ],
    );
    expect(bridge.stateName, 'happy');

    await Future<void>.delayed(const Duration(milliseconds: 40));
    expect(bridge.stateName, 'listening');

    final pushedStates = recordedCalls
        .where((c) => c.method == 'pushCompanionState')
        .map((c) => (c.arguments as Map)['state'])
        .toList();
    expect(
      pushedStates,
      containsAllInOrder(<String>['listening', 'thinking', 'acting', 'happy']),
    );
  });

  testWidgets(
    'HostTrayAndOrbController global hotkey & HostChatFirstShell deep-links',
    (tester) async {
      const channel = MethodChannel('intochat.os/host_shell_test_hotkey');
      final recordedCalls = <MethodCall>[];
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, (call) async {
            recordedCalls.add(call);
            return null;
          });
      addTearDown(() {
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(channel, null);
      });

      var consoleOpened = false;
      final tray = HostTrayAndOrbController(
        channel: channel,
        onOpenConsole: () => consoleOpened = true,
      );
      addTearDown(tray.dispose);

      await tray.setGlobalHotkey('Ctrl+Shift+Space');
      expect(tray.globalHotkey, 'Ctrl+Shift+Space');
      expect(
        recordedCalls.any(
          (c) =>
              c.method == 'setGlobalHotkey' &&
              (c.arguments as Map)['hotkey'] == 'Ctrl+Shift+Space',
        ),
        isTrue,
      );

      final codec = const StandardMethodCodec();
      await TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .handlePlatformMessage(
            channel.name,
            codec.encodeMethodCall(
              const MethodCall('onHostCommand', {'command': 'openConsole'}),
            ),
            (_) {},
          );
      expect(consoleOpened, isTrue);

      final backend = _FakeHostWindowBackend();
      final windowManager = HostWindowManager(backend: backend);
      final bridge = HostVoiceActionBridge(
        trayController: tray,
        windowManager: windowManager,
      );
      final router = ShellActivationRouter(
        readState: () =>
            const ShellRoutingState(currentBrain: 'local', isDesktopRoot: true),
        sendAct: (_, _) async => null,
      );
      final session = BrainSessionController(brainId: 'local');
      final chatController = ChatWorkspaceController(client: _FakeChatClient());
      addTearDown(() {
        chatController.dispose();
        bridge.dispose();
        windowManager.dispose();
        session.dispose();
      });

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.light(null),
          home: UiSeedThemeScope(
            seeds: UiThemeSeeds.warmPaper,
            child: BrainSessionScope(
              controller: session,
              child: Scaffold(
                body: HostChatFirstShell(
                  activationRouter: router,
                  onTogglePalette: () {},
                  windowManager: windowManager,
                  trayController: tray,
                  voiceBridge: bridge,
                  chatController: chatController,
                  updateReadyPill: const Text('Update Ready'),
                ),
              ),
            ),
          ),
        ),
      );

      expect(
        find.byKey(const ValueKey('host-update-ready-pill-slot')),
        findsOneWidget,
      );
      expect(find.text('Update Ready'), findsOneWidget);

      final shellState = tester.state<HostChatFirstShellState>(
        find.byType(HostChatFirstShell),
      );
      await shellState.handleDeepLink(
        Uri.parse('intochat://voice?persona=sizzy'),
      );
      expect(tray.mascotId, 'sizzy');
      expect(bridge.stateName, 'listening');

      await shellState.handleDeepLink(
        Uri.parse('intochat://chat?persona=yasya'),
      );
      expect(tray.mascotId, 'yasya');
    },
  );

  testWidgets(
    'InoCompanionOrbApp switches mascot live (ino -> sizzy -> yasya) and handles pill taps',
    (tester) async {
      final calls = <MethodCall>[];
      const testChannel = MethodChannel('intochat.os/host_shell_orb_test');
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        testChannel,
        (call) async {
          calls.add(call);
          return null;
        },
      );
      addTearDown(
        () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          testChannel,
          null,
        ),
      );

      await tester.pumpWidget(const InoCompanionOrbApp(channel: testChannel));
      await tester.pump();

      expect(
        tester.widget<InoOrbV2>(find.byType(InoOrbV2)).effectiveMascot,
        MascotId.ino,
      );
      expect(
        find.byKey(const ValueKey('assets/lottie/mascots/ino/ino_idle.json')),
        findsOneWidget,
      );

      // Right-click orb and switch to Sizzy.
      final orbCenter = tester.getCenter(
        find.byKey(const ValueKey('companion-mascot-root')),
      );
      await tester.tapAt(orbCenter, buttons: kSecondaryMouseButton);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Switch Mascot: Sizzy'));
      await tester.pumpAndSettle();

      expect(
        tester.widget<InoOrbV2>(find.byType(InoOrbV2)).effectiveMascot,
        MascotId.sizzy,
      );
      expect(
        find.byKey(
          const ValueKey('assets/lottie/mascots/sizzy/sizzy_idle.json'),
        ),
        findsOneWidget,
      );
      expect(
        calls.any(
          (c) =>
              c.method == 'setMascot' &&
              (c.arguments as Map)['mascot'] == 'sizzy',
        ),
        isTrue,
      );

      // Right-click orb and switch to Yasya.
      await tester.tapAt(orbCenter, buttons: kSecondaryMouseButton);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Switch Mascot: Yasya'));
      await tester.pumpAndSettle();

      expect(
        tester.widget<InoOrbV2>(find.byType(InoOrbV2)).effectiveMascot,
        MascotId.yasya,
      );
      expect(
        find.byKey(
          const ValueKey('assets/lottie/mascots/yasya/yasya_idle.json'),
        ),
        findsOneWidget,
      );

      // Tap [✎] expands inline prompt bar and resizes orb window (does not jump straight to openChat).
      await tester.tap(find.byKey(const ValueKey('companion-pill-chat')));
      await tester.pump();
      expect(
        find.byKey(const ValueKey('companion-inline-prompt-input')),
        findsOneWidget,
      );
      expect(
        calls.any(
          (c) =>
              c.method == 'setOrbWindowSize' &&
              (c.arguments as Map)['width'] == 340 &&
              (c.arguments as Map)['height'] == 176,
        ),
        isTrue,
      );
      expect(calls.any((c) => c.method == 'openChat'), isFalse);

      // Collapse inline prompt bar and tap orb to open Chat.
      await tester.tap(
        find.byKey(const ValueKey('companion-inline-prompt-close')),
      );
      await tester.pump();
      await tester.tap(find.byKey(const ValueKey('ino-companion-orb-button')));
      await tester.pump();
      expect(calls.any((c) => c.method == 'openChat'), isTrue);

      // Tap [🎙] Live Voice pill button.
      await tester.tap(find.byKey(const ValueKey('companion-pill-voice')));
      await tester.pump();
      expect(calls.any((c) => c.method == 'startVoiceRecord'), isTrue);
      expect(
        tester.widget<InoOrbV2>(find.byType(InoOrbV2)).effectivePersonaState,
        InoPersonaState.listening,
      );
    },
  );
}
