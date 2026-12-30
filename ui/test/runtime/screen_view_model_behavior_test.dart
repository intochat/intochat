import 'dart:async';

import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

import '../helpers/fake_screen_repository.dart';

PublishedScreenView _view(String title, int generation, String text) =>
    PublishedScreenView(
      title: title,
      generation: generation,
      root: TextUiNode(value: text),
    );

void main() {
  group('ScreenViewModel behavior', () {
    test('load fetches screen or child screen, increments refreshEpoch, and captures read errors', () async {
      final repo = FakeScreenRepository(
        view: _view('Home', 1, 'initial'),
        childViews: {'settings/ai': _view('AI', 2, 'child body')},
      );
      addTearDown(repo.close);

      final vm = ScreenViewModel(appId: 'ino', repository: repo);
      addTearDown(vm.dispose);

      await vm.load();
      expect(repo.readScreenCalls, ['ino']);
      expect(vm.view?.title, 'Home');
      expect(vm.view?.generation, 1);
      expect(vm.refreshEpoch, 1);
      expect(vm.error, isNull);
      expect(vm.loading, isFalse);

      repo.readError = StateError('kernel unreachable');
      await vm.load();
      expect(vm.error, isA<StateError>());
      expect(vm.loading, isFalse);

      repo.readError = null;
      await vm.load();
      expect(vm.error, isNull);
      expect(vm.refreshEpoch, 2);

      final childVm = ScreenViewModel(
        appId: 'settings',
        childPath: 'ai',
        repository: repo,
      );
      addTearDown(childVm.dispose);

      await childVm.load();
      expect(repo.readChildScreenCalls, [
        (parentAppId: 'settings', childPath: 'ai'),
      ]);
      expect(childVm.view?.title, 'AI');
      expect(childVm.view?.generation, 2);
    });

    test('startWatching applies equal/newer generations, ignores stale generations, and is idempotent', () async {
      final repo = FakeScreenRepository(view: _view('Chat', 5, 'gen 5'));
      addTearDown(repo.close);

      final vm = ScreenViewModel(appId: 'ino', repository: repo);
      addTearDown(vm.dispose);

      await vm.load();
      var notifications = 0;
      vm.addListener(() => notifications++);

      vm.startWatching();
      vm.startWatching(); // idempotent second call
      expect(repo.hasScreenListeners, isTrue);

      // Stale generation (< 5) is ignored.
      repo.emitView(_view('Chat', 4, 'stale'));
      await Future<void>.delayed(Duration.zero);
      expect(vm.view?.generation, 5);
      expect((vm.view?.root as TextUiNode).value, 'gen 5');
      expect(notifications, 0);

      // Equal generation (== 5) is applied.
      repo.emitView(_view('Chat', 5, 'updated 5'));
      await Future<void>.delayed(Duration.zero);
      expect(vm.view?.generation, 5);
      expect((vm.view?.root as TextUiNode).value, 'updated 5');
      expect(vm.refreshEpoch, 2);
      expect(notifications, 1);

      // Newer generation (> 5) is applied and clears prior actionError.
      repo.dispatchError = StateError('temporary');
      await vm.dispatch(const UiCommand(target: '.', signal: 'chat.send'));
      expect(vm.actionError, isNotNull);

      repo.emitView(_view('Chat', 6, 'gen 6'));
      await Future<void>.delayed(Duration.zero);
      expect(vm.view?.generation, 6);
      expect(vm.actionError, isNull);
      expect(vm.failedCommand, isNull);

      // Stream errors do not crash or unload the current view.
      repo.emitWatchError(StateError('sse dropped'));
      await Future<void>.delayed(Duration.zero);
      expect(vm.view?.generation, 6);
    });

    test('dispatch reloads screen on success and tracks actionError / clearActionError / retryFailedAction on failure', () async {
      var generation = 1;
      final repo = FakeScreenRepository(
        onReadScreen: (_) async => _view('Notes', generation, 'g$generation'),
        onDispatch: (_, _) async {
          generation++;
        },
      );
      addTearDown(repo.close);

      final vm = ScreenViewModel(appId: 'notes', repository: repo);
      addTearDown(vm.dispose);

      await vm.load();
      expect(vm.view?.generation, 1);

      const saveCmd = UiCommand(
        target: '.',
        signal: 'notes.save',
        value: 'hello',
      );
      await vm.dispatch(saveCmd);
      expect(repo.dispatched, [saveCmd]);
      expect(vm.view?.generation, 2);
      expect(vm.actionError, isNull);

      // Failing dispatch when a view is loaded sets actionError without clearing view.
      repo.dispatchError = StateError('disk full');
      const failCmd = UiCommand(target: '.', signal: 'notes.export');
      await vm.dispatch(failCmd);
      expect(vm.view?.generation, 2);
      expect(vm.error, isNull);
      expect(vm.actionError, isA<StateError>());
      expect(vm.failedCommand, failCmd);

      // clearActionError resets error state.
      vm.clearActionError();
      expect(vm.actionError, isNull);
      expect(vm.failedCommand, isNull);

      // Retry replays failed command once error clears.
      await vm.dispatch(failCmd);
      expect(vm.failedCommand, failCmd);
      repo.dispatchError = null;
      await vm.retryFailedAction();
      expect(vm.actionError, isNull);
      expect(vm.failedCommand, isNull);
      expect(vm.view?.generation, 3);
    });

    test(
      'dispatch error before any view is loaded records top-level error',
      () async {
        final repo = FakeScreenRepository(
          view: _view('Notes', 1, 'ok'),
          dispatchError: StateError('not loaded'),
        );
        addTearDown(repo.close);

        final vm = ScreenViewModel(appId: 'notes', repository: repo);
        addTearDown(vm.dispose);

        await vm.dispatch(const UiCommand(target: '.', signal: 'notes.init'));
        expect(vm.view, isNull);
        expect(vm.error, isA<StateError>());
        expect(vm.actionError, isNull);
      },
    );

    test('dispose cancels watch subscriptions and debounced viewChangedStream reloads', () async {
      final viewChanged = StreamController<void>.broadcast();
      addTearDown(viewChanged.close);

      final repo = FakeScreenRepository(view: _view('Chat', 1, 'v1'));
      addTearDown(repo.close);

      final vm = ScreenViewModel(
        appId: 'ino',
        repository: repo,
        viewChangedStream: viewChanged.stream,
      );
      await vm.load();
      vm.startWatching();
      expect(repo.hasScreenListeners, isTrue);
      expect(repo.readScreenCalls, hasLength(1));

      // Schedule a debounced reload, then dispose before the 150ms timer fires.
      viewChanged.add(null);
      vm.dispose();

      await Future<void>.delayed(const Duration(milliseconds: 220));
      expect(repo.hasScreenListeners, isFalse);
      expect(repo.readScreenCalls, hasLength(1));

      // Post-dispose pushes and calls are safely ignored.
      repo.emitView(_view('Chat', 2, 'v2'));
      await vm.load();
      vm.clearActionError();
      await vm.retryFailedAction();
      expect(vm.view?.generation, 1);
    });
  });
}
