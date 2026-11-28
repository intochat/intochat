import 'package:flutter/foundation.dart';

/// The UI child neurons (`Screen.Child<T>`, wire `refKind: 'child'`) mounted
/// right now, by the root neuron that owns them. A [ViewHost] for a child adds
/// its key path while it is mounted and removes it on dispose, so a window's
/// Live Brain shows the app's real child widgets instead of a fixed sketch.
class LiveChildNeurons extends ChangeNotifier {
  LiveChildNeurons._();

  static final LiveChildNeurons instance = LiveChildNeurons._();

  final Map<String, Map<String, int>> _byRoot = {};

  /// Adds one mount of [path] under [root]; the same child mounted twice (a
  /// window and its adaptive viewport) is one neuron until both are gone.
  void mount(String root, String path) {
    if (root.isEmpty || path.isEmpty) return;
    final children = _byRoot.putIfAbsent(root, () => {});
    final count = children[path] ?? 0;
    children[path] = count + 1;
    if (count == 0) _notifyLater();
  }

  void unmount(String root, String path) {
    final children = _byRoot[root];
    final count = children?[path];
    if (children == null || count == null) return;
    if (count > 1) {
      children[path] = count - 1;
      return;
    }
    children.remove(path);
    if (children.isEmpty) _byRoot.remove(root);
    _notifyLater();
  }

  /// The child key paths mounted under any root that names [appId], sorted.
  List<String> childrenOf(String appId) {
    final paths = <String>{};
    for (final entry in _byRoot.entries) {
      if (appIdOfRoot(entry.key) == appId) paths.addAll(entry.value.keys);
    }
    return paths.toList()..sort();
  }

  @visibleForTesting
  void clear() {
    _byRoot.clear();
    notifyListeners();
  }

  // Mounts happen while the tree builds; listeners rebuild after the frame.
  bool _scheduled = false;
  void _notifyLater() {
    if (_scheduled) return;
    _scheduled = true;
    Future.microtask(() {
      _scheduled = false;
      notifyListeners();
    });
  }
}

/// The app a root neuron name belongs to: `neuron://b/apps/tasks`,
/// `b/apps/tasks/view` and `app.tasks` all name `tasks`.
String? appIdOfRoot(String root) {
  var name = root.trim();
  if (name.startsWith('neuron://')) name = name.substring('neuron://'.length);
  final children = name.indexOf('/children/');
  if (children >= 0) name = name.substring(0, children);
  if (name.endsWith('/view')) name = name.substring(0, name.length - 5);
  final segments = name.split('/').where((s) => s.isNotEmpty).toList();
  if (segments.isEmpty) return null;
  final apps = segments.lastIndexOf('apps');
  if (apps >= 0 && apps < segments.length - 1) return segments[apps + 1];
  final last = segments.last;
  return last.startsWith('app.') ? last.substring(4) : null;
}
