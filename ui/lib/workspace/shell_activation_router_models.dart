part of 'shell_activation_router.dart';

@immutable
class ShellRoutingState {
  const ShellRoutingState({
    required this.currentBrain,
    this.isDesktopRoot = false,
    this.hasExplicitRoot = false,
    this.activationApp,
    this.rootName,
    this.focusedNeuron,
  });

  final String? currentBrain;
  final bool isDesktopRoot;
  final bool hasExplicitRoot;
  final String? activationApp;
  final String? rootName;
  final String? focusedNeuron;
}

class DesktopActivationDelegate {
  const DesktopActivationDelegate({
    required this.findOpenWindow,
    required this.focusWindow,
    required this.openApp,
    required this.onShowDesktopCleared,
    required this.onWindowNavigated,
    required this.requestShellOperation,
    this.onChatNavigate,
    this.onNotifyStandaloneActivation,
  });

  final DesktopWindowProjection? Function(String appId) findOpenWindow;
  final void Function(DesktopWindowProjection window) focusWindow;
  final Future<void> Function(String appId) openApp;
  final VoidCallback onShowDesktopCleared;
  final void Function({String? windowId, String? appId}) onWindowNavigated;
  final Future<void> Function(String app, String operation, String input)
  requestShellOperation;

  final void Function({
    required String mode,
    String? threadId,
    String? section,
  })?
  onChatNavigate;

  final ValueChanged<ShellActivation>? onNotifyStandaloneActivation;
}

@immutable
class ShellActivationResult {
  const ShellActivationResult({
    this.handled = false,
    this.refusedByDepartureGuard = false,
    this.refusalMessage,
    this.dispatchedNavigateTo = false,
    this.focusedExistingWindow = false,
    this.openedNewWindow = false,
  });

  final bool handled;
  final bool refusedByDepartureGuard;
  final String? refusalMessage;
  final bool dispatchedNavigateTo;
  final bool focusedExistingWindow;
  final bool openedNewWindow;
}

String? _extractRouteField(String? argsJson, List<String> keys) {
  final trimmed = argsJson?.trim();
  if (trimmed == null || trimmed.isEmpty) return null;
  try {
    final decoded = jsonDecode(trimmed);
    if (decoded is String) {
      final clean = decoded.trim();
      return clean.isEmpty ? null : clean;
    }
    if (decoded is Map) {
      for (final key in keys) {
        final raw = decoded[key];
        if (raw is String && raw.trim().isNotEmpty) return raw.trim();
      }
    }
  } catch (_) {
    return trimmed;
  }
  return null;
}
