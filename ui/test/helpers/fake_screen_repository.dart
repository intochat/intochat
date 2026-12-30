import 'dart:async';

import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

/// Shared test double for [ScreenRepository] and [WatchableScreenRepository].
///
/// Supports static or dynamic views, child screens, broadcast watch streams,
/// load/dispatch error injection, and call recording so test files do not
/// copy-paste ad-hoc repository fakes.
final class FakeScreenRepository implements WatchableScreenRepository {
  FakeScreenRepository({
    PublishedScreenView? view,
    Map<String, PublishedScreenView>? viewsByApp,
    Map<String, PublishedScreenView>? childViews,
    this.onReadScreen,
    this.onReadChildScreen,
    this.onDispatch,
    this.readError,
    this.childReadError,
    this.dispatchError,
  }) : _defaultView = view,
       _viewsByApp = Map<String, PublishedScreenView>.of(
         viewsByApp ?? const {},
       ),
       _childViews = Map<String, PublishedScreenView>.of(
         childViews ?? const {},
       );

  PublishedScreenView? _defaultView;
  final Map<String, PublishedScreenView> _viewsByApp;
  final Map<String, PublishedScreenView> _childViews;
  final Future<PublishedScreenView> Function(String appId)? onReadScreen;
  final Future<PublishedScreenView> Function(
    String parentAppId,
    String childPath,
  )?
  onReadChildScreen;
  final Future<void> Function(String appId, UiCommand command)? onDispatch;

  Object? readError;
  Object? childReadError;
  Object? dispatchError;

  final List<String> readScreenCalls = <String>[];
  final List<({String parentAppId, String childPath})> readChildScreenCalls =
      <({String parentAppId, String childPath})>[];
  final List<UiCommand> dispatched = <UiCommand>[];
  final List<({String appId, UiCommand command})> dispatchedCalls =
      <({String appId, UiCommand command})>[];

  final StreamController<PublishedScreenView> _screenController =
      StreamController<PublishedScreenView>.broadcast();
  final Map<String, StreamController<PublishedScreenView>> _childControllers =
      <String, StreamController<PublishedScreenView>>{};

  /// Updates the default view returned by [readScreen].
  set defaultView(PublishedScreenView value) => _defaultView = value;

  /// Sets the view returned for a specific [appId].
  void setView(String appId, PublishedScreenView view) {
    _viewsByApp[appId] = view;
  }

  /// Sets the child view returned for [childPath] (or `parentAppId/childPath`).
  void setChildView(String key, PublishedScreenView view) {
    _childViews[key] = view;
  }

  /// Pushes a live update to all listeners of [watchScreen].
  void emitView(PublishedScreenView view) {
    if (!_screenController.isClosed) {
      _screenController.add(view);
    }
  }

  /// Pushes an error to all listeners of [watchScreen].
  void emitWatchError(Object error) {
    if (!_screenController.isClosed) {
      _screenController.addError(error);
    }
  }

  /// Pushes a live update to listeners of [watchChildScreen] for [childPath].
  void emitChildView(String childPath, PublishedScreenView view) {
    final ctrl = _childControllers.putIfAbsent(
      childPath,
      StreamController<PublishedScreenView>.broadcast,
    );
    if (!ctrl.isClosed) {
      ctrl.add(view);
    }
  }

  /// Whether [watchScreen] currently has active listeners.
  bool get hasScreenListeners => _screenController.hasListener;

  /// Whether [watchChildScreen] for [childPath] has active listeners.
  bool hasChildListeners(String childPath) =>
      _childControllers[childPath]?.hasListener ?? false;

  /// Closes all internal stream controllers.
  Future<void> close() async {
    if (!_screenController.isClosed) {
      await _screenController.close();
    }
    for (final ctrl in _childControllers.values) {
      if (!ctrl.isClosed) {
        await ctrl.close();
      }
    }
  }

  @override
  Future<PublishedScreenView> readScreen(String appId) async {
    readScreenCalls.add(appId);
    if (readError != null) {
      throw readError!;
    }
    final handler = onReadScreen;
    if (handler != null) {
      return handler(appId);
    }
    final resolved = _viewsByApp[appId] ?? _defaultView;
    if (resolved != null) {
      return resolved;
    }
    throw StateError('No fake screen view configured for $appId.');
  }

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async {
    readChildScreenCalls.add((parentAppId: parentAppId, childPath: childPath));
    if (childReadError != null) {
      throw childReadError!;
    }
    final handler = onReadChildScreen;
    if (handler != null) {
      return handler(parentAppId, childPath);
    }
    final resolved =
        _childViews['$parentAppId/$childPath'] ??
        _childViews[childPath] ??
        _viewsByApp[parentAppId] ??
        _defaultView;
    if (resolved != null) {
      return resolved;
    }
    throw StateError(
      'No fake child screen view configured for $parentAppId/$childPath.',
    );
  }

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
    dispatchedCalls.add((appId: appId, command: command));
    if (dispatchError != null) {
      throw dispatchError!;
    }
    final handler = onDispatch;
    if (handler != null) {
      await handler(appId, command);
    }
  }

  @override
  Stream<PublishedScreenView> watchScreen(String appId) =>
      _screenController.stream;

  @override
  Stream<PublishedScreenView> watchChildScreen(
    String parentAppId,
    String childPath,
  ) => _childControllers
      .putIfAbsent(childPath, StreamController<PublishedScreenView>.broadcast)
      .stream;
}
