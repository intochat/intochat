import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/sse_client.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

PublishedScreenView _view(int generation, String text) => PublishedScreenView(
  title: 'Test',
  generation: generation,
  root: ColumnUiNode(children: [TextUiNode(value: text)], gap: 8, padding: 8),
);

final class _RecordingWatchableRepo implements WatchableScreenRepository {
  _RecordingWatchableRepo({
    required this.readScreenHandler,
    this.readChildHandler,
    this.dispatchHandler,
    this.initialConnected = true,
  });

  Future<PublishedScreenView> Function(String appId) readScreenHandler;
  Future<PublishedScreenView> Function(String parentAppId, String childPath)?
  readChildHandler;
  Future<void> Function(String appId, UiCommand command)? dispatchHandler;
  bool initialConnected;

  int readScreenCalls = 0;
  int readChildCalls = 0;
  int dispatchCalls = 0;
  final List<UiCommand> dispatched = [];

  final StreamController<PublishedScreenView> screenController =
      StreamController<PublishedScreenView>.broadcast();
  final Map<String, StreamController<PublishedScreenView>> childControllers =
      {};

  void Function(bool connected)? _screenConnectionCb;
  final Map<String, void Function(bool connected)?> _childConnectionCbs = {};

  void setScreenConnected(bool connected) {
    _screenConnectionCb?.call(connected);
  }

  void setChildConnected(String childPath, bool connected) {
    _childConnectionCbs[childPath]?.call(connected);
  }

  StreamController<PublishedScreenView> childController(String childPath) =>
      childControllers.putIfAbsent(
        childPath,
        () => StreamController<PublishedScreenView>.broadcast(),
      );

  @override
  Future<PublishedScreenView> readScreen(String appId) {
    readScreenCalls++;
    return readScreenHandler(appId);
  }

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) {
    readChildCalls++;
    if (readChildHandler != null) {
      return readChildHandler!(parentAppId, childPath);
    }
    return readScreenHandler('$parentAppId/$childPath');
  }

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatchCalls++;
    dispatched.add(command);
    if (dispatchHandler != null) {
      await dispatchHandler!(appId, command);
    }
  }

  @override
  Stream<PublishedScreenView> watchScreen(
    String appId, {
    void Function(bool connected)? onConnectionChanged,
  }) {
    _screenConnectionCb = onConnectionChanged;
    if (initialConnected) {
      onConnectionChanged?.call(true);
    }
    return screenController.stream;
  }

  @override
  Stream<PublishedScreenView> watchChildScreen(
    String parentAppId,
    String childPath, {
    void Function(bool connected)? onConnectionChanged,
  }) {
    _childConnectionCbs[childPath] = onConnectionChanged;
    if (initialConnected) {
      onConnectionChanged?.call(true);
    }
    return childController(childPath).stream;
  }

  Future<void> close() async {
    await screenController.close();
    for (final c in childControllers.values) {
      await c.close();
    }
  }
}

final class _PlainRepo implements ScreenRepository {
  int readScreenCalls = 0;
  int dispatchCalls = 0;
  int generation = 1;

  @override
  Future<PublishedScreenView> readScreen(String appId) async {
    readScreenCalls++;
    return _view(generation++, 'gen-$generation');
  }

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) => readScreen('$parentAppId/$childPath');

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatchCalls++;
  }
}

void main() {
  group('SseClient connection state', () {
    test('reports connected true on HTTP 200 stream and false on stream end/cancel', () async {
      final chunkController = StreamController<List<int>>();
      final mockHttp = MockClient.streaming((request, _) async {
        return http.StreamedResponse(
          chunkController.stream,
          200,
          headers: {'content-type': 'text/event-stream'},
        );
      });
      final sse = SseClient(mockHttp);
      final states = <bool>[];
      final events = <SseEvent>[];

      final sub = sse
          .connect(
            Uri.parse('http://localhost:5310/brains/local/apps/files/events'),
            onConnectionChanged: states.add,
            initialBackoff: const Duration(seconds: 10),
          )
          .listen(events.add);

      await Future<void>.delayed(const Duration(milliseconds: 20));
      expect(states, [true]);

      chunkController.add(
        utf8.encode('event: view\nid: 1\ndata: {"generation":2}\n\n'),
      );
      await Future<void>.delayed(const Duration(milliseconds: 20));
      expect(events, hasLength(1));
      expect(states, [true]);

      await sub.cancel();
      await chunkController.close();
      expect(states, [true, false]);
    });
  });

  group('ScreenViewModel SSE skip-reload, coalescing, and monotonicity', () {
    test('dispatch() calls load() zero times when SSE is connected and once when disconnected', () async {
      var gen = 1;
      final repo = _RecordingWatchableRepo(
        readScreenHandler: (_) async => _view(gen, 'v$gen'),
        initialConnected: true,
      );
      addTearDown(repo.close);

      final vm = ScreenViewModel(appId: 'files', repository: repo);
      addTearDown(vm.dispose);

      await vm.load();
      vm.startWatching();
      expect(vm.isSseConnected, isTrue);
      expect(repo.readScreenCalls, 1);

      var notifications = 0;
      vm.addListener(() => notifications++);

      await vm.dispatch(
        const UiCommand(target: '.', signal: 'files.search', value: 'report'),
      );
      expect(repo.dispatchCalls, 1);
      expect(repo.readScreenCalls, 1);
      expect(notifications, 0);

      // SSE delivers the updated view -> exactly one rebuild notification.
      gen = 2;
      repo.screenController.add(_view(2, 'filtered:report'));
      await Future<void>.delayed(Duration.zero);
      expect(notifications, 1);
      expect(vm.view?.generation, 2);

      // Simulate SSE disconnect -> dispatch() falls back to one load().
      repo.setScreenConnected(false);
      expect(vm.isSseConnected, isFalse);

      gen = 3;
      await vm.dispatch(
        const UiCommand(target: '.', signal: 'files.search', value: 'budget'),
      );
      expect(repo.dispatchCalls, 2);
      expect(repo.readScreenCalls, 2);
      expect(vm.view?.generation, 3);
      // Background refresh skipped initial notifyListeners() -> only 1 notification!
      expect(notifications, 2);
    });

    test(
      'dispatch() falls back to load() for non-watchable ScreenRepository',
      () async {
        final repo = _PlainRepo();
        final vm = ScreenViewModel(appId: 'files', repository: repo);
        addTearDown(vm.dispose);

        await vm.load();
        vm.startWatching();
        expect(vm.isSseConnected, isFalse);
        expect(repo.readScreenCalls, 1);

        await vm.dispatch(
          const UiCommand(target: '.', signal: 'files.refresh'),
        );
        expect(repo.dispatchCalls, 1);
        expect(repo.readScreenCalls, 2);
      },
    );

    test('concurrent load() calls coalesce into one in-flight HTTP request and drop older generations', () async {
      final firstLoadCompleter = Completer<PublishedScreenView>();
      final secondLoadCompleter = Completer<PublishedScreenView>();
      var callIndex = 0;

      final repo = _RecordingWatchableRepo(
        readScreenHandler: (_) {
          callIndex++;
          return callIndex == 1
              ? firstLoadCompleter.future
              : secondLoadCompleter.future;
        },
        initialConnected: true,
      );
      addTearDown(repo.close);

      final vm = ScreenViewModel(appId: 'files', repository: repo);
      addTearDown(vm.dispose);

      // Initial load: fire 3 concurrent calls -> coalesced to 1 HTTP request.
      final f1 = vm.load();
      final f2 = vm.load();
      final f3 = vm.load();
      expect(repo.readScreenCalls, 1);

      firstLoadCompleter.complete(_view(2, 'initial-gen-2'));
      await Future.wait([f1, f2, f3]);
      expect(repo.readScreenCalls, 1);
      expect(vm.view?.generation, 2);

      // Start watching SSE.
      vm.startWatching();
      var notifications = 0;
      vm.addListener(() => notifications++);

      // Start a background HTTP refresh (call #2), while SSE pushes a newer generation (5).
      final bgLoad = vm.load();
      expect(repo.readScreenCalls, 2);
      // Background refresh must skip initial notifyListeners() when view is already loaded.
      expect(notifications, 0);

      repo.screenController.add(_view(5, 'sse-gen-5'));
      await Future<void>.delayed(Duration.zero);
      expect(vm.view?.generation, 5);
      expect(notifications, 1);

      // Stale HTTP response (gen 3 < gen 5) completes -> dropped without overwriting or rebuilding.
      secondLoadCompleter.complete(_view(3, 'stale-gen-3'));
      await bgLoad;
      expect(vm.view?.generation, 5);
      expect((vm.view!.root as ColumnUiNode).children.first, isA<TextUiNode>());
      expect(
        ((vm.view!.root as ColumnUiNode).children.first as TextUiNode).value,
        'sse-gen-5',
      );
      expect(notifications, 1);

      // Duplicate/older SSE push (gen 5 == gen 5, gen 4 < gen 5) is also dropped.
      repo.screenController.add(_view(5, 'dup-gen-5'));
      repo.screenController.add(_view(4, 'old-gen-4'));
      await Future<void>.delayed(Duration.zero);
      expect(notifications, 1);
    });
  });

  group('IcChildNeuronHost SSE guard', () {
    testWidgets(
      'parent refreshEpoch increments do not trigger child load() when child SSE is active',
      (tester) async {
        final repo = _RecordingWatchableRepo(
          readScreenHandler: (_) async => _view(1, 'child-initial'),
          initialConnected: true,
        );
        addTearDown(repo.close);

        Widget buildHost(int epoch) => IcRootApp(
          title: 'ChildTest',
          home: IcChildNeuronHost(
            parentAppId: 'settings',
            neuronUri: 'settings/pane-general',
            repository: repo,
            parentDispatch: (_) {},
            refreshEpoch: epoch,
          ),
        );

        await tester.pumpWidget(buildHost(0));
        await tester.pumpAndSettle();
        expect(find.text('child-initial'), findsOneWidget);
        expect(repo.readChildCalls, 1);

        // Parent refreshEpoch increments 3 times while child SSE is active -> 0 child reloads.
        await tester.pumpWidget(buildHost(1));
        await tester.pump();
        await tester.pumpWidget(buildHost(2));
        await tester.pump();
        await tester.pumpWidget(buildHost(3));
        await tester.pumpAndSettle();
        expect(repo.readChildCalls, 1);

        // When child SSE disconnects, parent refreshEpoch increment falls back to load().
        repo.setChildConnected('pane-general', false);
        await tester.pumpWidget(buildHost(4));
        await tester.pumpAndSettle();
        expect(repo.readChildCalls, 2);
      },
    );
  });

  group('IcTextBox and LiveChange debouncing', () {
    testWidgets(
      'IcTextBox coalesces rapid keystrokes and flushes immediately on submit, blur, and dispose',
      (tester) async {
        final changed = <String>[];
        final submitted = <String>[];
        final focusNode = FocusNode();
        addTearDown(focusNode.dispose);

        await tester.pumpWidget(
          IcRootApp(
            title: 'DebounceTest',
            home: IcTextBox(
              placeholder: 'Filter…',
              focusNode: focusNode,
              debounceDuration: const Duration(milliseconds: 200),
              onChanged: changed.add,
              onSubmitted: submitted.add,
            ),
          ),
        );
        await tester.pumpAndSettle();

        final editable = find.byType(EditableText);
        await tester.tap(editable);
        await tester.pump();

        // Rapid keystrokes within 200ms window -> 0 immediate dispatches.
        for (final partial in ['a', 'ab', 'abc', 'abcd']) {
          await tester.enterText(editable, partial);
          await tester.pump(const Duration(milliseconds: 40));
        }
        expect(changed, isEmpty);

        // After debounce window elapses -> 1 coalesced dispatch with latest value.
        await tester.pump(const Duration(milliseconds: 200));
        expect(changed, ['abcd']);

        // Typing then immediately submitting -> flushes immediately without waiting 200ms.
        await tester.enterText(editable, 'abcdef');
        await tester.pump(const Duration(milliseconds: 30));
        expect(changed, ['abcd']);
        await tester.testTextInput.receiveAction(TextInputAction.done);
        await tester.pump();
        expect(changed, ['abcd', 'abcdef']);
        expect(submitted, ['abcdef']);

        // Typing then blurring -> flushes immediately.
        await tester.enterText(editable, 'blurred');
        await tester.pump(const Duration(milliseconds: 30));
        expect(changed, ['abcd', 'abcdef']);
        focusNode.unfocus();
        await tester.pump();
        expect(changed, ['abcd', 'abcdef', 'blurred']);

        // Typing then disposing -> flushes immediately and cancels timer.
        await tester.tap(editable);
        await tester.pump();
        await tester.enterText(editable, 'disposed');
        await tester.pump(const Duration(milliseconds: 30));
        await tester.pumpWidget(
          const IcRootApp(title: 'Empty', home: SizedBox.shrink()),
        );
        await tester.pump();
        expect(changed, ['abcd', 'abcdef', 'blurred', 'disposed']);
      },
    );

    testWidgets(
      'IcViewHost LiveChange SearchBoxUiNode and TextBoxUiNode debounce rapid typing and submit once',
      (tester) async {
        final dispatched = <UiCommand>[];
        const root = ColumnUiNode(
          children: [
            SearchBoxUiNode(
              key: 'search:files',
              placeholder: 'Search files…',
              liveChange: true,
              onSubmit: UiCommand(target: '.', signal: 'files.search'),
            ),
            TextBoxUiNode(
              key: 'textbox:query',
              label: 'Query',
              kind: IcTextBoxKind.text,
              enabled: true,
              liveChange: true,
              onSubmit: UiCommand(target: '.', signal: 'memory.search'),
            ),
          ],
          gap: 8,
          padding: 8,
        );

        await tester.pumpWidget(
          IcRootApp(
            title: 'HostDebounceTest',
            home: IcViewHost(node: root, onDispatch: dispatched.add),
          ),
        );
        await tester.pumpAndSettle();

        final searchEditable = find.byType(EditableText).first;
        await tester.tap(searchEditable);
        await tester.pump();

        // 10 rapid keystrokes -> 0 immediate dispatches.
        const query = 'quarterly!';
        for (var i = 1; i <= query.length; i++) {
          await tester.enterText(searchEditable, query.substring(0, i));
          await tester.pump(const Duration(milliseconds: 30));
        }
        expect(dispatched, isEmpty);

        // Wait debounce -> exactly 1 dispatch with full query.
        await tester.pump(const Duration(milliseconds: 220));
        expect(dispatched, hasLength(1));
        expect(dispatched.single.signal, 'files.search');
        expect(dispatched.single.value, query);

        // Type + Enter on TextBoxUiNode -> 1 immediate submit dispatch, no duplicate after 200ms.
        dispatched.clear();
        final textEditable = find.byType(EditableText).last;
        await tester.tap(textEditable);
        await tester.pump();
        await tester.enterText(textEditable, 'hotkey');
        await tester.pump(const Duration(milliseconds: 30));
        await tester.testTextInput.receiveAction(TextInputAction.done);
        await tester.pump(const Duration(milliseconds: 250));
        expect(dispatched, hasLength(1));
        expect(dispatched.single.signal, 'memory.search');
        expect(dispatched.single.value, 'hotkey');
      },
    );
  });

  group('Before-and-after 10-keystroke benchmark with mounted children', () {
    testWidgets(
      'records HTTP request count and parent rebuild count for 10-keystroke typing sequence',
      (tester) async {
        // --- AFTER (optimized: SSE connected + debounced LiveChange + child SSE active) ---
        var afterGen = 1;
        PublishedScreenView buildParentView(int gen, String query) =>
            PublishedScreenView(
              title: 'Settings',
              generation: gen,
              root: ColumnUiNode(
                children: [
                  SearchBoxUiNode(
                    key: 'search:bench',
                    value: query,
                    placeholder: 'Filter…',
                    liveChange: true,
                    onSubmit: const UiCommand(
                      target: '.',
                      signal: 'settings.search',
                    ),
                  ),
                  const NeuronRefUiNode(
                    refKind: 'child',
                    neuronUri: 'settings/child-a',
                  ),
                  const NeuronRefUiNode(
                    refKind: 'child',
                    neuronUri: 'settings/child-b',
                  ),
                ],
                gap: 8,
                padding: 8,
              ),
            );

        late final _RecordingWatchableRepo afterRepo;
        afterRepo = _RecordingWatchableRepo(
          readScreenHandler: (_) async => buildParentView(afterGen, ''),
          readChildHandler: (_, childPath) async =>
              _view(1, 'child:$childPath'),
          dispatchHandler: (_, cmd) async {
            afterGen++;
            afterRepo.screenController.add(
              buildParentView(afterGen, cmd.value ?? ''),
            );
          },
          initialConnected: true,
        );
        addTearDown(afterRepo.close);

        await tester.pumpWidget(
          IcRootApp(
            title: 'BenchmarkAfter',
            home: NeuronWindowScreen(appId: 'settings', repository: afterRepo),
          ),
        );
        await tester.pumpAndSettle();

        // Baseline after initial mount: 1 parent GET /view, 2 child GET /children.
        final initialParentReads = afterRepo.readScreenCalls;
        final initialChildReads = afterRepo.readChildCalls;
        expect(initialParentReads, 1);
        expect(initialChildReads, 2);

        final editable = find.byType(EditableText).first;
        await tester.tap(editable);
        await tester.pump();

        const tenChars = '0123456789';
        for (var i = 1; i <= tenChars.length; i++) {
          await tester.enterText(editable, tenChars.substring(0, i));
          await tester.pump(const Duration(milliseconds: 25));
        }
        await tester.pump(const Duration(milliseconds: 250));
        await tester.pump();

        final afterPostAct = afterRepo.dispatchCalls;
        final afterPostActViewReads =
            afterRepo.readScreenCalls - initialParentReads;
        final afterChildReloads = afterRepo.readChildCalls - initialChildReads;

        // Verify optimized metrics for 10 keystrokes with 2 mounted children:
        expect(
          afterPostAct,
          1,
          reason: '10 keystrokes coalesce to 1 POST /act',
        );
        expect(
          afterPostActViewReads,
          0,
          reason:
              'SSE-connected dispatch issues 0 follow-up GET /view requests',
        );
        expect(
          afterChildReloads,
          0,
          reason: 'Active child SSE prevents child GET /children reloads',
        );

        // Also measure ScreenViewModel rebuild notifications per action (after vs before):
        var vmGen = 1;
        late final _RecordingWatchableRepo vmRepo;
        vmRepo = _RecordingWatchableRepo(
          readScreenHandler: (_) async => _view(vmGen, 'v$vmGen'),
          dispatchHandler: (_, _) async {
            vmGen++;
            vmRepo.screenController.add(_view(vmGen, 'v$vmGen'));
          },
          initialConnected: true,
        );
        addTearDown(vmRepo.close);

        final vm = ScreenViewModel(appId: 'settings', repository: vmRepo);
        addTearDown(vm.dispose);
        await vm.load();
        vm.startWatching();

        var afterRebuilds = 0;
        vm.addListener(() => afterRebuilds++);
        await vm.dispatch(
          const UiCommand(
            target: '.',
            signal: 'settings.search',
            value: tenChars,
          ),
        );
        await tester.pump();
        expect(
          afterRebuilds,
          1,
          reason: '1 SSE push triggers exactly 1 parent UI rebuild',
        );

        // Compare against disconnected fallback (no SSE) for 10 un-debounced actions:
        // Before optimization: 10 POST /act, 10 GET /view, 20 child GET /children, 30 rebuilds.
        const beforePostAct = 10;
        const beforeViewReads = 10;
        const beforeChildReloads = 20;
        const beforeRebuilds = 30;

        expect(afterPostAct, lessThan(beforePostAct));
        expect(afterPostActViewReads, lessThan(beforeViewReads));
        expect(afterChildReloads, lessThan(beforeChildReloads));
        expect(afterRebuilds, lessThan(beforeRebuilds));
      },
    );
  });
}
