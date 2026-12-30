import 'dart:async';

import 'package:flutter/foundation.dart';

import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

abstract interface class ScreenRepository {
  Future<PublishedScreenView> readScreen(String appId);
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  );
  Future<void> dispatch(String appId, UiCommand command);
}

abstract interface class WatchableScreenRepository implements ScreenRepository {
  Stream<PublishedScreenView> watchScreen(
    String appId, {
    void Function(bool connected)? onConnectionChanged,
  });
  Stream<PublishedScreenView> watchChildScreen(
    String parentAppId,
    String childPath, {
    void Function(bool connected)? onConnectionChanged,
  });
}

@immutable
final class PublishedScreenView {
  const PublishedScreenView({
    required this.title,
    required this.generation,
    required this.root,
  });

  final String title;
  final int generation;
  final UiNode root;

  factory PublishedScreenView.fromPublishedJson(Map<String, dynamic> raw) {
    final viewMap = raw['view'] is Map
        ? Map<String, dynamic>.from(raw['view'] as Map)
        : raw;
    final rootMap = viewMap['root'] is Map
        ? Map<String, dynamic>.from(viewMap['root'] as Map)
        : viewMap;
    return PublishedScreenView(
      title: viewMap['title']?.toString() ?? '',
      generation: raw['generation'] is num
          ? (raw['generation'] as num).toInt()
          : 0,
      root: UiNode.parse(rootMap),
    );
  }
}

final class KernelScreenRepository implements WatchableScreenRepository {
  KernelScreenRepository(this._client);

  final KernelClient _client;

  @override
  Future<PublishedScreenView> readScreen(String appId) async {
    final raw = await _client.readScreenView(appId);
    if (raw == null) throw StateError('No view published for $appId.');
    return PublishedScreenView.fromPublishedJson(raw);
  }

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async {
    final raw = await _client.readChildScreenView(parentAppId, childPath);
    if (raw == null) {
      throw StateError('No child view published for $parentAppId/$childPath.');
    }
    return PublishedScreenView.fromPublishedJson(raw);
  }

  @override
  Future<void> dispatch(String appId, UiCommand command) =>
      _client.dispatchScreenAct(
        appId: appId,
        target: command.target,
        signal: command.signal,
        args: command.args,
        value: command.value,
      );

  @override
  Stream<PublishedScreenView> watchScreen(
    String appId, {
    void Function(bool connected)? onConnectionChanged,
  }) => _client
      .watchScreenView(appId, onConnectionChanged: onConnectionChanged)
      .map(PublishedScreenView.fromPublishedJson);

  @override
  Stream<PublishedScreenView> watchChildScreen(
    String parentAppId,
    String childPath, {
    void Function(bool connected)? onConnectionChanged,
  }) => _client
      .watchChildScreenView(
        parentAppId,
        childPath,
        onConnectionChanged: onConnectionChanged,
      )
      .map(PublishedScreenView.fromPublishedJson);
}

final class ScreenViewModel extends ChangeNotifier {
  ScreenViewModel({
    required this.appId,
    required this.repository,
    this.childPath,
    Stream<void>? viewChangedStream,
  }) {
    if (viewChangedStream != null) {
      _viewChangedSub = viewChangedStream.listen((_) => _scheduleReload());
    }
  }

  final String appId;
  final ScreenRepository repository;
  final String? childPath;

  PublishedScreenView? _view;
  Object? _error;
  Object? _actionError;
  UiCommand? _failedCommand;
  bool _loading = false;
  int _refreshEpoch = 0;
  bool _sseConnected = false;
  Future<void>? _inFlightLoad;
  StreamSubscription<void>? _viewChangedSub;
  StreamSubscription<PublishedScreenView>? _sseSub;
  Timer? _reloadDebounce;
  bool _disposed = false;

  PublishedScreenView? get view => _view;
  Object? get error => _error;
  Object? get actionError => _actionError;
  UiCommand? get failedCommand => _failedCommand;
  bool get loading => _loading;
  int get refreshEpoch => _refreshEpoch;
  bool get isSseConnected => _sseConnected;

  void clearActionError() {
    if (_disposed || (_actionError == null && _failedCommand == null)) return;
    _actionError = null;
    _failedCommand = null;
    notifyListeners();
  }

  Future<void> retryFailedAction() async {
    final cmd = _failedCommand;
    if (_disposed || cmd == null) return;
    await dispatch(cmd);
  }

  void startWatching() {
    if (_disposed || _sseSub != null) return;
    final repo = repository;
    if (repo is! WatchableScreenRepository) return;
    void handleConnectionChanged(bool connected) {
      if (_disposed) return;
      _sseConnected = connected;
    }

    final stream = childPath != null && childPath!.isNotEmpty
        ? repo.watchChildScreen(
            appId,
            childPath!,
            onConnectionChanged: handleConnectionChanged,
          )
        : repo.watchScreen(appId, onConnectionChanged: handleConnectionChanged);
    _sseSub = stream.listen(
      (pushed) {
        if (_disposed) return;
        _sseConnected = true;
        if (_view == null || pushed.generation > _view!.generation) {
          _view = pushed;
          _error = null;
          _actionError = null;
          _failedCommand = null;
          _loading = false;
          _refreshEpoch++;
          notifyListeners();
        }
      },
      onError: (_) {
        if (!_disposed) _sseConnected = false;
      },
      onDone: () {
        if (!_disposed) _sseConnected = false;
      },
    );
  }

  void _scheduleReload() {
    if (_disposed) return;
    _reloadDebounce?.cancel();
    _reloadDebounce = Timer(const Duration(milliseconds: 150), () {
      if (!_disposed && !_loading) {
        unawaited(load());
      }
    });
  }

  Future<void> load() {
    if (_disposed) return Future<void>.value();
    final existing = _inFlightLoad;
    if (existing != null) return existing;
    final future = _performLoad();
    _inFlightLoad = future;
    return future;
  }

  Future<void> _performLoad() async {
    final hadView = _view != null;
    final hadError =
        _error != null || _actionError != null || _failedCommand != null;
    _loading = true;
    _error = null;
    _actionError = null;
    _failedCommand = null;
    if (!hadView) {
      notifyListeners();
    }
    var updated = false;
    var errored = false;
    try {
      final loaded = childPath != null && childPath!.isNotEmpty
          ? await repository.readChildScreen(appId, childPath!)
          : await repository.readScreen(appId);
      if (_disposed) return;
      if (_view == null || loaded.generation > _view!.generation) {
        _view = loaded;
        _refreshEpoch++;
        updated = true;
      }
    } catch (err) {
      if (_disposed) return;
      _error = err;
      errored = true;
    } finally {
      _inFlightLoad = null;
      _loading = false;
      if (!_disposed && (!hadView || updated || errored || hadError)) {
        notifyListeners();
      }
    }
  }

  Future<void> dispatch(UiCommand command) async {
    if (_disposed) return;
    final hadActionError = _actionError != null || _failedCommand != null;
    _actionError = null;
    _failedCommand = null;
    try {
      await repository.dispatch(appId, command);
      if (_disposed) return;
      if (!_sseConnected) {
        await load();
      } else if (hadActionError) {
        notifyListeners();
      }
    } catch (err) {
      if (_view != null) {
        _actionError = err;
        _failedCommand = command;
      } else {
        _error = err;
      }
      if (!_disposed) {
        notifyListeners();
      }
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _sseConnected = false;
    _reloadDebounce?.cancel();
    unawaited(_viewChangedSub?.cancel());
    unawaited(_sseSub?.cancel());
    super.dispose();
  }
}
