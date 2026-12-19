import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'window_models.dart';
import 'window_studio_actions_section.dart';

export 'window_studio_actions_section.dart';

/// Shared host managing [AppTestingMenuPopover] positioning, action dispatch
/// through [DesktopWindowActions], and automatic dismissal.
class WindowTestingMenuHost extends StatelessWidget {
  const WindowTestingMenuHost({
    super.key,
    required this.actions,
    required this.open,
    required this.onDismiss,
    required this.topOffset,
    required this.child,
    this.alignment = Alignment.topRight,
    this.horizontalInset = 10.0,
    this.popoverWidth = 320.0,
    this.clipBehavior = Clip.none,
  });

  final DesktopWindowActions actions;
  final bool open;
  final VoidCallback onDismiss;
  final double topOffset;
  final Widget child;
  final Alignment alignment;
  final double horizontalInset;
  final double popoverWidth;
  final Clip clipBehavior;

  @override
  Widget build(BuildContext context) {
    final w = actions.window;
    final alignLeft = alignment.x < 0;

    return Stack(
      clipBehavior: clipBehavior,
      children: [
        child,
        if (open)
          Positioned(
            left: alignLeft ? horizontalInset : null,
            right: alignLeft ? null : horizontalInset,
            top: topOffset,
            width: popoverWidth,
            child: AppTestingMenuPopover(
              window: w,
              executionMode: w.executionMode,
              onSelectMode: (mode) {
                actions.switchExecutionMode(mode, context);
                onDismiss();
              },
              onReload: () {
                actions.reload();
                onDismiss();
              },
              onResetSandbox: () {
                actions.hardRestartSandbox(context);
                onDismiss();
              },
              onInspectSandbox: () {
                actions.inspectSandbox();
                onDismiss();
              },
              onOpenAppSettings: actions.canOpenAppSettings
                  ? () {
                      onDismiss();
                      actions.openAppSettings();
                    }
                  : null,
              onOpenInBrowser: w.appStatus.externalUrl.isEmpty
                  ? null
                  : () {
                      onDismiss();
                      unawaited(openInBrowser(w.appStatus.externalUrl));
                    },
              onAskCreativeDirector: actions.onAskCreativeDirector == null
                  ? null
                  : () {
                      onDismiss();
                      actions.onAskCreativeDirector!();
                    },
              onRevealInFiles: actions.onRevealInFiles == null
                  ? null
                  : () {
                      onDismiss();
                      actions.onRevealInFiles!();
                    },
              onShareToSpaceChannel: actions.onShareToSpaceChannel == null
                  ? null
                  : () {
                      onDismiss();
                      actions.onShareToSpaceChannel!();
                    },
            ),
          ),
      ],
    );
  }
}

/// Floating options, Studio AI actions, & testing menu anchored to the app window.
class AppTestingMenuPopover extends StatelessWidget {
  const AppTestingMenuPopover({
    super.key,
    required this.window,
    required this.executionMode,
    required this.onSelectMode,
    required this.onReload,
    required this.onResetSandbox,
    required this.onInspectSandbox,
    this.onOpenAppSettings,
    this.onOpenInBrowser,
    this.onAskCreativeDirector,
    this.onRevealInFiles,
    this.onShareToSpaceChannel,
    this.onRunTests,
    this.showDeveloperSections = kDebugMode,
  });

  final DesktopWindowState window;
  final String executionMode;
  final ValueChanged<String> onSelectMode;
  final VoidCallback onReload;
  final VoidCallback onResetSandbox;
  final VoidCallback onInspectSandbox;
  final VoidCallback? onOpenAppSettings;
  final VoidCallback? onOpenInBrowser;
  final VoidCallback? onAskCreativeDirector;
  final VoidCallback? onRevealInFiles;
  final VoidCallback? onShareToSpaceChannel;
  final VoidCallback? onRunTests;
  final bool showDeveloperSections;

  static const _modes = [
    ('wasm-ui', 'WASM Web UI', LucideIcons.globe),
    ('mcp', 'MCP Server', LucideIcons.server),
  ];

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final isStudio = isArtCraftStudioWindowApp(window.appId);

    return UiAcrylicSurface(
      key: ValueKey('window-settings-popover-${window.id}'),
      padding: const EdgeInsets.all(12),
      borderRadius: BorderRadius.circular(UiTokens.of(context).card),
      shadows: UiShadows.xl(c),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              IcAppIcon(
                appId: window.appId,
                accentHex: window.accentHex,
                size: 24,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      window.title,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                    Text(
                      window.neuronUri,
                      style: UiType.textStyle(
                        12,
                        color: c.textMuted,
                        tnum: true,
                      ),
                    ),
                  ],
                ),
              ),
              TagPill(
                label: DesktopWindowState.formatExecutionMode(executionMode),
                tone: TagTone.accent,
              ),
            ],
          ),
          const SizedBox(height: 10),
          if (onOpenInBrowser != null) ...[
            UiMixButton.preset(
              key: const ValueKey('window-open-in-browser-btn'),
              label: 'Open in browser',
              style: UiMixButtonStyle.secondary,
              compact: true,
              iconData: LucideIcons.externalLink,
              onPressed: onOpenInBrowser,
            ),
            const SizedBox(height: 6),
          ],
          if (onOpenAppSettings != null) ...[
            UiMixButton.preset(
              key: const ValueKey('window-open-app-settings-btn'),
              label: 'App settings',
              style: UiMixButtonStyle.secondary,
              compact: true,
              iconData: LucideIcons.slidersHorizontal,
              onPressed: onOpenAppSettings,
            ),
            const SizedBox(height: 6),
          ],
          if (isStudio)
            WindowStudioActionsSection(
              studioTitle: window.title,
              onAskCreativeDirector: onAskCreativeDirector,
              onRevealInFiles: onRevealInFiles,
              onShareToSpaceChannel: onShareToSpaceChannel,
            ),
          if (showDeveloperSections) ...[
            Divider(height: 1, color: c.borderHairline),
            const SizedBox(height: 8),
            Text(
              'EXECUTION MODE',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w700,
                color: c.textMuted,
              ),
            ),
            const SizedBox(height: 6),
            for (final (id, label, icon) in _modes)
              Padding(
                padding: const EdgeInsets.only(bottom: 4),
                child: GestureDetector(
                  key: ValueKey('exec-mode-$id'),
                  onTap: () => onSelectMode(id),
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 10,
                        vertical: 6,
                      ),
                      decoration: BoxDecoration(
                        color: executionMode == id
                            ? c.accentTint
                            : c.surfaceSunk.withValues(alpha: 0.55),
                        borderRadius: BorderRadius.circular(
                          UiTokens.of(context).xs,
                        ),
                        border: Border.all(
                          color: executionMode == id
                              ? c.accent
                              : c.borderHairline,
                        ),
                      ),
                      child: Row(
                        children: [
                          Icon(
                            icon,
                            size: 13,
                            color: executionMode == id ? c.accent : c.textMuted,
                          ),
                          const SizedBox(width: 8),
                          Expanded(
                            child: Text(
                              label,
                              style: UiType.textStyle(
                                12,
                                weight: executionMode == id
                                    ? FontWeight.w600
                                    : FontWeight.w500,
                                color: executionMode == id
                                    ? c.textStrong
                                    : c.textBody,
                              ),
                            ),
                          ),
                          if (executionMode == id)
                            Icon(LucideIcons.check, size: 13, color: c.accent),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            const SizedBox(height: 8),
            Divider(height: 1, color: c.borderHairline),
            const SizedBox(height: 8),
            Text(
              'TESTING & SANDBOX CONTROLS',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w700,
                color: c.textMuted,
              ),
            ),
            const SizedBox(height: 6),
            Row(
              children: [
                Expanded(
                  child: UiMixButton.preset(
                    key: const ValueKey('window-sandbox-reset-btn'),
                    label: 'Reset Sandbox',
                    style: UiMixButtonStyle.secondary,
                    compact: true,
                    iconData: LucideIcons.rotateCcw,
                    onPressed: onResetSandbox,
                  ),
                ),
                const SizedBox(width: 6),
                Expanded(
                  child: UiMixButton.preset(
                    key: const ValueKey('window-sandbox-inspect-btn'),
                    label: '3D Creator',
                    style: UiMixButtonStyle.primary,
                    compact: true,
                    iconData: LucideIcons.brainCircuit,
                    onPressed: onInspectSandbox,
                  ),
                ),
              ],
            ),
          ],
        ],
      ),
    );
  }
}
