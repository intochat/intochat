import 'package:flutter/widgets.dart';

class FocusRegistry {
  FocusRegistry();

  static final FocusRegistry instance = FocusRegistry();

  final Map<String, GlobalKey> _keys = {};

  void register(String target, GlobalKey key) => _keys[target] = key;

  void unregister(String target, [GlobalKey? key]) {
    if (key == null || identical(_keys[target], key)) _keys.remove(target);
  }

  Iterable<String> get targets => _keys.keys;

  Rect? resolve(String target) {
    final box = _keys[target]?.currentContext?.findRenderObject();
    if (box is! RenderBox || !box.attached || !box.hasSize) return null;
    return box.localToGlobal(Offset.zero) & box.size;
  }
}
