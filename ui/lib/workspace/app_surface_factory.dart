import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'chat/chat_workspace_controller.dart';
import 'chat/chat_workspace_window.dart';
import 'friends/friends_controller.dart';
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
    final Widget surface = switch (normalized) {
      'ino' || 'chat' => ChatWorkspaceWindow(
        key: ValueKey('$keyPrefix:chat:$windowId'),
        session: session,
        initialMode: chatInitialMode,
        initialThreadId: chatInitialThreadId,
        initialFriendsTab: chatInitialFriendsTab,
        navigationNonce: chatNavigationNonce,
      ),
      'friends' => ChatWorkspaceWindow(
        key: ValueKey('$keyPrefix:friends-chat:$windowId'),
        session: session,
        initialMode: ChatWorkspaceMode.people,
        initialFriendsTab: chatInitialFriendsTab,
        navigationNonce: chatNavigationNonce,
      ),
      // All software/<owner>/<name> packages (local or Cloud) render via ViewHost:
      _ => ViewHost(
        key: ValueKey('$keyPrefix:$viewportUri:$reloadEpoch'),
        kind: 'viewport',
        name: viewportUri,
        signals: session.journalFor(viewportUri),
        overrides: ViewHostOverrides(
          onActivate: (activation) =>
              unawaited(router.activate(activation, sourceAppId: appId)),
        ),
      ),
    };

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
