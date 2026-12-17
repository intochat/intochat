import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

class DesktopWindowState extends ChangeNotifier {
  DesktopWindowState({
    required this.id,
    required this.appId,
    required this.title,
    required this.neuronUri,
    this.bounds = const Rect.fromLTWH(80, 48, 860, 560),
    this.zoomed = false,
    this.minimized = false,
    this.isPinned = false,
    this.executionMode = 'wasm-ui',
    this.accentHex,
  });

  final int id;
  final String appId;
  String title;
  final String neuronUri;
  Rect bounds;
  bool zoomed;
  bool minimized;
  bool isPinned;
  String executionMode;
  int reloadEpoch = 0;
  String? sandboxStatusBadge;
  final String? accentHex;

  /// What the app inside asked the title bar to show (status dot, "Open in browser").
  WindowAppStatus appStatus = WindowAppStatus.none;

  void setAppStatus(WindowAppStatus next) {
    if (next == appStatus) return;
    appStatus = next;
    notifyListeners();
  }

  static String formatExecutionMode(String mode) {
    return switch (mode.toLowerCase()) {
      'wasm-ui' => 'WASM Web UI',
      'mcp' => 'MCP Server',
      _ => mode,
    };
  }

  void moveBy(Offset delta, Size desk) {
    if (zoomed) return;
    final nextLeft = (bounds.left + delta.dx).clamp(
      0.0,
      (desk.width - 160).clamp(0.0, double.infinity),
    );
    final nextTop = (bounds.top + delta.dy).clamp(
      0.0,
      (desk.height - 80).clamp(0.0, double.infinity),
    );
    bounds = Rect.fromLTWH(nextLeft, nextTop, bounds.width, bounds.height);
    notifyListeners();
  }

  void resizeBy({
    required Offset delta,
    required bool left,
    required bool top,
    required bool right,
    required bool bottom,
    Size minSize = const Size(360, 260),
  }) {
    if (zoomed) return;
    var l = bounds.left;
    var t = bounds.top;
    var r = bounds.right;
    var b = bounds.bottom;
    if (left) {
      l = (l + delta.dx).clamp(0.0, r - minSize.width);
    }
    if (right) {
      r = (r + delta.dx).clamp(l + minSize.width, 4096.0);
    }
    if (top) {
      t = (t + delta.dy).clamp(0.0, b - minSize.height);
    }
    if (bottom) {
      b = (b + delta.dy).clamp(t + minSize.height, 4096.0);
    }
    bounds = Rect.fromLTRB(l, t, r, b);
    notifyListeners();
  }

  void setBounds(Rect nextBounds) {
    bounds = nextBounds;
    notifyListeners();
  }

  void toggleZoom() {
    zoomed = !zoomed;
    notifyListeners();
  }

  void setMinimized(bool value) {
    minimized = value;
    notifyListeners();
  }

  void setPinned(bool value) {
    isPinned = value;
    notifyListeners();
  }

  void togglePinned() {
    isPinned = !isPinned;
    notifyListeners();
  }

  void setExecutionMode(String mode) {
    executionMode = mode;
    sandboxStatusBadge = 'Mode: ${formatExecutionMode(mode)}';
    notifyListeners();
  }

  void recordReload() {
    reloadEpoch++;
    sandboxStatusBadge = 'Reloaded';
    notifyListeners();
  }

  void recordHardRestart() {
    reloadEpoch++;
    sandboxStatusBadge = 'Sandbox Restarted';
    notifyListeners();
  }
}

class DesktopTabSpec {
  const DesktopTabSpec({
    required this.key,
    required this.label,
    required this.selected,
    this.onTap,
  });

  final String key;
  final String label;
  final bool selected;
  final VoidCallback? onTap;
}

const double kDesktopTitleBarHeight = 38.0;
const double kSpatialCardHeaderHeight = 42.0;

/// Visual chrome variant rendered by [WindowHeaderBar].
enum WindowChromeVariant {
  /// Free-floating desktop window title bar (`38px`) with macOS-style traffic
  /// lights on the left, centered app identity, and snap/reload/pin/options
  /// actions on the right.
  floating,

  /// Spatial canvas card header (`42px`) with clickable app identity + menu
  /// chevron on the left, inline tab strip in the middle, and
  /// reload/pin/zoom/close actions on the right.
  spatialCard,
}

/// Single cohesive action/command delegate bound once per window.
///
/// Owns all [DesktopWindowState] mutations (`togglePinned`, `recordReload`,
/// `recordHardRestart`, `setExecutionMode`) and host/shell dispatch so floating
/// windows and spatial canvas cards share one mutation path, consistent toast
/// feedback, and a single `reloadEpoch` increment.
class DesktopWindowActions {
  const DesktopWindowActions({
    required this.window,
    this.onFocus,
    this.onClose,
    this.onMinimize,
    this.onToggleZoom,
    this.onPin,
    this.onReload,
    this.onHardRestartSandbox,
    this.onSwitchExecutionMode,
    this.onInspectSandbox,
    this.onOpenAppSettings,
    this.onAskCreativeDirector,
    this.onRevealInFiles,
    this.onShareToSpaceChannel,
    this.onStateMutated,
    this.onToast,
  });

  final DesktopWindowState window;
  final VoidCallback? onFocus;
  final VoidCallback? onClose;
  final VoidCallback? onMinimize;
  final VoidCallback? onToggleZoom;
  final VoidCallback? onPin;
  final VoidCallback? onReload;
  final VoidCallback? onHardRestartSandbox;
  final ValueChanged<String>? onSwitchExecutionMode;
  final VoidCallback? onInspectSandbox;
  final VoidCallback? onOpenAppSettings;
  final VoidCallback? onAskCreativeDirector;
  final VoidCallback? onRevealInFiles;
  final VoidCallback? onShareToSpaceChannel;
  final VoidCallback? onStateMutated;
  final ValueChanged<String>? onToast;

  bool get canOpenAppSettings => onOpenAppSettings != null;

  void focus() => onFocus?.call();

  void close() => onClose?.call();

  void minimize() => onMinimize?.call();

  void toggleZoom() {
    if (onToggleZoom != null) {
      onToggleZoom!();
    } else {
      window.toggleZoom();
    }
  }

  void togglePin() {
    window.togglePinned();
    onPin?.call();
    onStateMutated?.call();
  }

  void reload() {
    window.recordReload();
    onReload?.call();
    onStateMutated?.call();
  }

  void hardRestartSandbox([BuildContext? context]) {
    window.recordHardRestart();
    onHardRestartSandbox?.call();
    onStateMutated?.call();
    _emitToast(context, 'Hard-restarted isolated sandbox for ${window.title}');
  }

  void switchExecutionMode(String mode, [BuildContext? context]) {
    window.setExecutionMode(mode);
    onSwitchExecutionMode?.call(mode);
    onStateMutated?.call();
    _emitToast(
      context,
      'Switched execution mode to ${DesktopWindowState.formatExecutionMode(mode)}',
    );
  }

  void inspectSandbox() => onInspectSandbox?.call();

  void openAppSettings() => onOpenAppSettings?.call();

  void _emitToast(BuildContext? context, String message) {
    if (onToast != null) {
      onToast!(message);
    } else if (context != null && context.mounted) {
      showKitToast(context, message);
    }
  }
}
