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

final class KernelScreenRepository implements ScreenRepository {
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
  bool _loading = false;
  int _refreshEpoch = 0;
  StreamSubscription<void>? _viewChangedSub;
  Timer? _reloadDebounce;
  bool _disposed = false;

  PublishedScreenView? get view => _view;
  Object? get error => _error;
  bool get loading => _loading;
  int get refreshEpoch => _refreshEpoch;

  void _scheduleReload() {
    if (_disposed) return;
    _reloadDebounce?.cancel();
    _reloadDebounce = Timer(const Duration(milliseconds: 150), () {
      if (!_disposed && !_loading) {
        unawaited(load());
      }
    });
  }

  Future<void> load() async {
    if (_disposed) return;
    _loading = true;
    _error = null;
    notifyListeners();
    try {
      _view = childPath != null && childPath!.isNotEmpty
          ? await repository.readChildScreen(appId, childPath!)
          : await repository.readScreen(appId);
      _refreshEpoch++;
    } catch (err) {
      _error = err;
    } finally {
      _loading = false;
      if (!_disposed) {
        notifyListeners();
      }
    }
  }

  Future<void> dispatch(UiCommand command) async {
    try {
      await repository.dispatch(appId, command);
      await load();
    } catch (err) {
      _error = err;
      if (!_disposed) {
        notifyListeners();
      }
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _reloadDebounce?.cancel();
    unawaited(_viewChangedSub?.cancel());
    super.dispose();
  }
}
