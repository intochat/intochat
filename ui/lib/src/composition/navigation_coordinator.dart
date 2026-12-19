import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

/// Immutable entry in [NavigationCoordinator]'s unified cross-surface history stack.
@immutable
final class NavigationEntry {
  const NavigationEntry({
    required this.targetUri,
    this.fromNeuron,
    this.transition = 'fade-through',
    this.argsJson,
    this.correlationId,
    required this.timestamp,
  });

  final String targetUri;
  final String? fromNeuron;
  final String transition;
  final String? argsJson;
  final String? correlationId;
  final DateTime timestamp;

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is NavigationEntry &&
          other.targetUri == targetUri &&
          other.fromNeuron == fromNeuron &&
          other.transition == transition &&
          other.argsJson == argsJson &&
          other.correlationId == correlationId;

  @override
  int get hashCode =>
      Object.hash(targetUri, fromNeuron, transition, argsJson, correlationId);
}

/// Evaluates whether leaving [from] for [toUri] is allowed (`INavigatedFrom` /
/// `ui.navigate-from`), returning `true` when departure may proceed.
typedef NavigationDepartureGuard = Future<bool> Function(
  NavigationEntry from,
  String? toUri, {
  required bool force,
});

/// Performs an actual navigation to [entry].
typedef NavigationArrivalHandler = Future<void> Function(NavigationEntry entry);

/// Opens [leftAppId] and [rightAppId] side-by-side in split view.
typedef SplitNavigationHandler = Future<void> Function(
  String leftAppId,
  String rightAppId,
  double ratio,
);

/// Focuses or launches [windowOrAppId].
typedef WindowFocusHandler = Future<void> Function(String windowOrAppId);

/// Keyboard intents bound by the OS shell (`⌘[` / `Alt+Left`, `⌘]` / `Alt+Right`,
/// `⌘K` / `Ctrl+K`, `Esc`).
final class NavigationBackIntent extends Intent {
  const NavigationBackIntent();
}

final class NavigationForwardIntent extends Intent {
  const NavigationForwardIntent();
}

final class CommandPaletteIntent extends Intent {
  const CommandPaletteIntent();
}

final class DismissOverlayIntent extends Intent {
  const DismissOverlayIntent();
}

/// Canonical keyboard shortcut bindings for [NavigationCoordinator] and
/// desktop shell overlays (`SPEC.md` §4.1).
final Map<ShortcutActivator, Intent> kNavigationShortcuts =
    <ShortcutActivator, Intent>{
      const SingleActivator(LogicalKeyboardKey.bracketLeft, meta: true):
          const NavigationBackIntent(),
      const SingleActivator(LogicalKeyboardKey.arrowLeft, alt: true):
          const NavigationBackIntent(),
      const SingleActivator(LogicalKeyboardKey.bracketRight, meta: true):
          const NavigationForwardIntent(),
      const SingleActivator(LogicalKeyboardKey.arrowRight, alt: true):
          const NavigationForwardIntent(),
      const SingleActivator(LogicalKeyboardKey.keyK, meta: true):
          const CommandPaletteIntent(),
      const SingleActivator(LogicalKeyboardKey.keyK, control: true):
          const CommandPaletteIntent(),
      const SingleActivator(LogicalKeyboardKey.escape):
          const DismissOverlayIntent(),
    };

/// Unified cross-surface navigation coordinator (`INavigation`) maintaining a
/// bounded history stack ([maxDepth] = `64`), departure guard integration
/// (`ui.navigate-from`), and typed routing for `os.nav.*` signals.
class NavigationCoordinator extends ChangeNotifier {
  NavigationCoordinator({
    this.maxDepth = 64,
    this.onNavigate,
    this.onDepartureGuard,
    this.onOpenInSplit,
    this.onFocusWindow,
  }) : assert(maxDepth > 0);

  /// Canonical signal constants matching `IntoChat.OS.UI.NavigationContracts`.
  static const String osNavTo = 'os.nav.to';
  static const String osNavBack = 'os.nav.back';
  static const String osNavSplit = 'os.nav.split';
  static const String osNavFocus = 'os.nav.focus';
  static const String osNavDeepLink = 'os.nav.deeplink';
  static const String uiNavigateTo = 'ui.navigate-to';
  static const String uiNavigateFrom = 'ui.navigate-from';

  final int maxDepth;
  final NavigationArrivalHandler? onNavigate;
  final NavigationDepartureGuard? onDepartureGuard;
  final SplitNavigationHandler? onOpenInSplit;
  final WindowFocusHandler? onFocusWindow;

  final List<NavigationEntry> _entries = <NavigationEntry>[];
  int _index = -1;
  int _epoch = 0;

  List<NavigationEntry> get entries => List.unmodifiable(_entries);
  int get currentIndex => _index;
  NavigationEntry? get current =>
      (_index >= 0 && _index < _entries.length) ? _entries[_index] : null;
  bool get canGoBack => _index > 0;
  bool get canGoForward => _index >= 0 && _index + 1 < _entries.length;

  /// Navigates to [targetUri], checking [onDepartureGuard] (`ui.navigate-from`)
  /// when leaving a current entry unless [force] is `true`.
  Future<bool> navigateTo(
    String targetUri, {
    String? fromNeuron,
    String transition = 'fade-through',
    String? argsJson,
    String? correlationId,
    bool checkDepartureGuard = true,
    bool force = false,
    bool triggerCallbacks = true,
  }) async {
    final cleanUri = targetUri.trim();
    if (cleanUri.isEmpty) return false;

    final opEpoch = ++_epoch;
    final prev = current;
    if (checkDepartureGuard && prev != null && onDepartureGuard != null) {
      final allowed = await onDepartureGuard!(prev, cleanUri, force: force);
      if (!allowed || opEpoch != _epoch) return false;
    }

    final latestPrev = current;
    final entry = NavigationEntry(
      targetUri: cleanUri,
      fromNeuron: fromNeuron ?? latestPrev?.targetUri,
      transition: transition.trim().isEmpty
          ? 'fade-through'
          : transition.trim(),
      argsJson: argsJson,
      correlationId: correlationId,
      timestamp: DateTime.now().toUtc(),
    );

    if (_index >= 0 && _index + 1 < _entries.length) {
      _entries.removeRange(_index + 1, _entries.length);
    }
    _entries.add(entry);
    if (_entries.length > maxDepth) {
      _entries.removeAt(0);
    }
    _index = _entries.length - 1;
    notifyListeners();
    if (triggerCallbacks) {
      await onNavigate?.call(entry);
    }
    return true;
  }

  /// Navigates backward in the unified history stack, respecting
  /// [onDepartureGuard] (`ui.navigate-from`) unless [force] is `true`.
  Future<bool> navigateBack({
    bool force = false,
    bool triggerCallbacks = true,
  }) async {
    if (!canGoBack) return false;
    final opEpoch = ++_epoch;
    final from = _entries[_index];
    final target = _entries[_index - 1];
    if (onDepartureGuard != null) {
      final allowed = await onDepartureGuard!(
        from,
        target.targetUri,
        force: force,
      );
      if (!allowed || opEpoch != _epoch) return false;
    }
    if (!canGoBack) return false;
    _index--;
    final next = _entries[_index];
    notifyListeners();
    if (triggerCallbacks) {
      await onNavigate?.call(next);
    }
    return true;
  }

  /// Navigates forward in the unified history stack, respecting
  /// [onDepartureGuard] (`ui.navigate-from`) unless [force] is `true`.
  Future<bool> navigateForward({
    bool force = false,
    bool triggerCallbacks = true,
  }) async {
    if (!canGoForward) return false;
    final opEpoch = ++_epoch;
    final from = _entries[_index];
    final target = _entries[_index + 1];
    if (onDepartureGuard != null) {
      final allowed = await onDepartureGuard!(
        from,
        target.targetUri,
        force: force,
      );
      if (!allowed || opEpoch != _epoch) return false;
    }
    if (!canGoForward) return false;
    _index++;
    final next = _entries[_index];
    notifyListeners();
    if (triggerCallbacks) {
      await onNavigate?.call(next);
    }
    return true;
  }

  /// Opens [leftAppId] and [rightAppId] side-by-side in split view (`os.nav.split`).
  Future<void> openInSplit(
    String leftAppId,
    String rightAppId, {
    double ratio = 0.5,
  }) async {
    final handler = onOpenInSplit;
    if (handler != null) {
      await handler(leftAppId, rightAppId, ratio.clamp(0.2, 0.8));
    }
  }

  /// Focuses an existing window or launches [windowOrAppId] (`os.nav.focus`).
  Future<void> focusWindow(String windowOrAppId) async {
    final handler = onFocusWindow;
    if (handler != null) {
      await handler(windowOrAppId);
    }
  }

  /// Dispatches an `os.nav.*` wire signal payload.
  Future<bool> handleSignal(
    String signal, [
    Map<String, Object?> args = const {},
  ]) async {
    switch (signal.trim().toLowerCase()) {
      case osNavTo:
        final target = '${args['targetUri'] ?? args['TargetUri'] ?? ''}';
        return navigateTo(
          target,
          fromNeuron: (args['fromNeuron'] ?? args['FromNeuron']) as String?,
          transition:
              '${args['transition'] ?? args['Transition'] ?? 'fade-through'}',
        );
      case osNavBack:
        final force = (args['force'] ?? args['Force']) == true;
        return navigateBack(force: force);
      case osNavSplit:
        final left = '${args['leftAppId'] ?? args['LeftAppId'] ?? ''}';
        final right = '${args['rightAppId'] ?? args['RightAppId'] ?? ''}';
        final rawRatio = args['ratio'] ?? args['Ratio'];
        final ratio = rawRatio is num ? rawRatio.toDouble() : 0.5;
        if (left.isEmpty || right.isEmpty) return false;
        await openInSplit(left, right, ratio: ratio);
        return true;
      case osNavFocus:
        final target =
            '${args['windowOrAppId'] ?? args['WindowOrAppId'] ?? ''}';
        if (target.isEmpty) return false;
        await focusWindow(target);
        return true;
      case osNavDeepLink:
        final uri = '${args['uri'] ?? args['Uri'] ?? ''}';
        final source = (args['sourceAppId'] ?? args['SourceAppId']) as String?;
        return navigateTo(uri, fromNeuron: source);
      default:
        return false;
    }
  }

  /// Clears history entries (for example on brain switch) and cancels any
  /// pending departure guard continuations.
  void clear() {
    _epoch++;
    if (_entries.isEmpty && _index == -1) return;
    _entries.clear();
    _index = -1;
    notifyListeners();
  }
}
