import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../host/companion/companion_settings_panel.dart';
import '../src/browser/ino_browser_panel.dart';
import 'chat/chat_workspace_controller.dart';
import 'chat/chat_workspace_window.dart';
import 'codebase/codebase_workspace_window.dart';
import 'files/files_workspace_window.dart';
import 'friends/friends_controller.dart';
import 'media/media_gallery_window.dart';
import 'notes/notes_recorder_window.dart';
import 'shell_activation_router.dart';

/// Shared widget factory that builds the pure content surface for any IntoChat
/// app (`chat`/`ino`, `friends`, `codebase`, `files`, `media`, `browser`, or
/// any `IScreen` / `ViewHost` such as `figcraft`, `filmcraft`, `photocraft`,
/// `artcraft`, `creator`, `marketplace`, `settings`, `screen.dynamic/*`).
///
/// Used identically by both `LiveDesktopShell` (`SovereignBareMetalShellMode`)
/// and `HostChatFirstShell` / secondary native OS windows (`HostOsShellMode`)
/// so zero app surface code is duplicated.
abstract final class AppSurfaceFactory {
  /// Builds the app surface for [appId] and [viewportUri].
  static Widget build({
    required String windowId,
    required String appId,
    required String viewportUri,
    required BrainSessionController session,
    required ShellActivationRouter router,
    required void Function(String appId, {String? openInput}) onLaunchApp,
    required String keyPrefix,
    ValueChanged<WindowAppStatus>? onStatus,
    void Function({required String mode, String? threadId, String? section})?
    onChatNavigate,
    ChatWorkspaceMode chatInitialMode = ChatWorkspaceMode.thread,
    String? chatInitialThreadId,
    FriendsTab? chatInitialFriendsTab,
    int chatNavigationNonce = 0,
    int reloadEpoch = 0,
  }) {
    final normalized = _normalizeAppId(appId);
    final Widget surface;

    switch (normalized) {
      case 'codebase':
        surface = CodebaseWorkspaceWindow(
          key: ValueKey('$keyPrefix:codebase:$windowId'),
          session: session,
          viewportUri: viewportUri,
          onOpenInoThread: (threadId) {
            onChatNavigate?.call(mode: 'thread', threadId: threadId);
            onLaunchApp('ino');
          },
          viewHostOverrides: ViewHostOverrides(
            onActivate: (activation) =>
                unawaited(router.activate(activation, sourceAppId: appId)),
          ),
        );
      case 'browser':
        surface = InoBrowserPanel(
          key: ValueKey('$keyPrefix:browser:$windowId'),
          apiBaseUrl:
              session.client?.baseUri.toString() ?? 'http://127.0.0.1:5000',
        );
      case 'files':
        surface = FilesWorkspaceWindow(
          key: ValueKey('$keyPrefix:files:$windowId'),
          session: session,
          onAskIno: (_) => onLaunchApp('ino'),
          onOpenSettings: () => onLaunchApp('settings'),
          onOpenStudio: (studioId, docPath) =>
              onLaunchApp(studioId, openInput: docPath),
        );
      case 'media':
        surface = MediaGalleryWindow(
          key: ValueKey('$keyPrefix:media:$windowId'),
          session: session,
          onOpenStudio: (studioId, docPath) =>
              onLaunchApp(studioId, openInput: docPath),
          onRevealInFiles: (_) => onLaunchApp('files'),
        );
      case 'notes':
        surface = NotesRecorderWindow(
          key: ValueKey('$keyPrefix:notes:$windowId'),
          onAskIno: (_) => onLaunchApp('ino'),
        );
      case 'ino':
      case 'chat':
        surface = ChatWorkspaceWindow(
          key: ValueKey('$keyPrefix:chat:$windowId'),
          session: session,
          initialMode: chatInitialMode,
          initialThreadId: chatInitialThreadId,
          initialFriendsTab: chatInitialFriendsTab,
          navigationNonce: chatNavigationNonce,
        );
      case 'friends':
        surface = ChatWorkspaceWindow(
          key: ValueKey('$keyPrefix:friends-chat:$windowId'),
          session: session,
          initialMode: ChatWorkspaceMode.people,
          initialFriendsTab: chatInitialFriendsTab,
          navigationNonce: chatNavigationNonce,
        );
      case 'settings':
      case 'companion_settings':
        surface = SettingsWithCompanionSurface(
          key: ValueKey('$keyPrefix:settings-shell:$windowId'),
          initialTabIndex: normalized == 'companion_settings' ? 1 : 0,
          settingsSurface: ViewHost(
            key: ValueKey('$keyPrefix:$viewportUri:$reloadEpoch'),
            kind: 'viewport',
            name: viewportUri,
            signals: session.journalFor(viewportUri),
            overrides: ViewHostOverrides(
              onActivate: (activation) =>
                  unawaited(router.activate(activation, sourceAppId: appId)),
            ),
          ),
        );
      default:
        surface = ViewHost(
          key: ValueKey('$keyPrefix:$viewportUri:$reloadEpoch'),
          kind: 'viewport',
          name: viewportUri,
          signals: session.journalFor(viewportUri),
          overrides: ViewHostOverrides(
            onActivate: (activation) =>
                unawaited(router.activate(activation, sourceAppId: appId)),
          ),
        );
    }

    if (onStatus == null) return surface;
    return WindowStatusScope(onStatus: onStatus, child: surface);
  }

  /// Resolves a default viewport URI for [appId] when launching a standalone
  /// native window outside a server-projected [DesktopWindowProjection].
  static String defaultViewportUriFor(String appId, {required String brainId}) {
    final normalized = _normalizeAppId(appId);
    if (normalized.startsWith('screen.dynamic/')) {
      return '$brainId/$normalized';
    }
    return '$brainId/apps/$normalized';
  }

  static String _normalizeAppId(String appId) {
    final lower = appId.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring('app.'.length) : lower;
  }
}
