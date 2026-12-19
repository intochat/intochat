import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../features/browser/ino_browser_panel.dart';
import 'chat/chat_workspace_controller.dart';
import 'chat/chat_workspace_window.dart';
import 'codebase/codebase_workspace_window.dart';
import 'files/files_workspace_window.dart';
import 'friends/friends_controller.dart';
import 'media/media_gallery_window.dart';
import 'notes/notes_recorder_window.dart';
import 'shell_activation_router.dart';

abstract final class AppSurfaceFactory {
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
      case 'mesh':
        surface = MeshWorkspaceView(
          key: ValueKey('$keyPrefix:mesh:$windowId'),
          apiBaseUrl:
              session.client?.baseUri.toString() ?? 'http://127.0.0.1:5000',
          localBrainId: MeshBrainId(
            session.brainId.isEmpty ? 'local-brain' : session.brainId,
          ),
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
