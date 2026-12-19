part of 'workspace_app.dart';

extension _WorkspaceAppOverlays on WorkspaceAppState {
  Widget _buildHomeShell(UiThemeSeeds activeSeeds) => Shortcuts(
    shortcuts: kNavigationShortcuts,
    child: Actions(
      actions: <Type, Action<Intent>>{
        CommandPaletteIntent: CallbackAction<CommandPaletteIntent>(
          onInvoke: (_) {
            _update(() => _paletteOpen = !_paletteOpen);
            return null;
          },
        ),
        NavigationBackIntent: CallbackAction<NavigationBackIntent>(
          onInvoke: (_) {
            if (_navigationCoordinator.canGoBack) {
              unawaited(_navigationCoordinator.navigateBack());
            }
            return null;
          },
        ),
        NavigationForwardIntent: CallbackAction<NavigationForwardIntent>(
          onInvoke: (_) {
            if (_navigationCoordinator.canGoForward) {
              unawaited(_navigationCoordinator.navigateForward());
            }
            return null;
          },
        ),
        DismissOverlayIntent: CallbackAction<DismissOverlayIntent>(
          onInvoke: (_) {
            if (_paletteOpen) {
              _update(() => _paletteOpen = false);
            }
            return null;
          },
        ),
      },
      child: Scaffold(
        body: Stack(
          fit: StackFit.expand,
          children: [
            _rootName != null && _brain != null && _session != null
                ? BrainSessionScope(
                    controller: _session!,
                    child: SafeArea(child: _buildActiveShellSurface()),
                  )
                : _buildStartupFallback(),
            if (_session case final BrainSessionController activeSession)
              _buildIncomingCallBanner(activeSession),
            if (_departureRefusal case final String refusalMessage)
              _buildDepartureRefusalBanner(refusalMessage),
            if (_paletteOpen) _buildCommandPalette(activeSeeds),
            Positioned.fill(
              child: DesktopChromeOverlayHost(
                guestChrome: DesktopGuestChromeConfig(
                  showPill:
                      _isGuestSession &&
                      !_isDesktopRoot &&
                      widget.programmingClient?.chromeless != true,
                  remaining: _guestRemaining,
                  onSaveBrain: _triggerSaveGuestBrain,
                  useSafeArea: true,
                ),
              ),
            ),
          ],
        ),
      ),
    ),
  );

  Widget _buildStartupFallback() => Center(
    child: ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 440),
      child: Padding(
        padding: const EdgeInsets.all(24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Text(
              _startupError?.toString() ??
                  widget.statusMessage ??
                  'Connect to your brain to begin.',
              textAlign: TextAlign.center,
            ),
            if (_startupError != null) ...[
              const SizedBox(height: 16),
              Wrap(
                spacing: 12,
                runSpacing: 8,
                alignment: WrapAlignment.center,
                children: [
                  FilledButton(
                    key: const ValueKey('workspace-startup-retry'),
                    onPressed: () {
                      _update(() => _startupError = null);
                      unawaited(_start());
                    },
                    child: const Text('Retry'),
                  ),
                  if (widget.onSwitchAccount != null)
                    OutlinedButton(
                      key: const ValueKey('workspace-startup-switch-account'),
                      onPressed: () => unawaited(widget.onSwitchAccount!()),
                      child: const Text('Sign out'),
                    ),
                ],
              ),
            ],
          ],
        ),
      ),
    ),
  );

  Widget _buildIncomingCallBanner(BrainSessionController activeSession) =>
      ListenableBuilder(
        listenable: activeSession,
        builder: (context, _) {
          final incoming = activeSession.activeIncomingCallNotification;
          if (incoming == null) return const SizedBox.shrink();
          final parsed = BrainSessionController.parseIncomingCallActionUrl(
            incoming.actionUrl,
          );
          final c = UiColors.of(context);
          return Positioned(
            top: 12,
            left: 16,
            right: 16,
            child: SafeArea(
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 560),
                  child: Material(
                    key: const ValueKey('workspace-incoming-call-banner'),
                    elevation: 10,
                    borderRadius: BorderRadius.circular(14),
                    color: c.surfaceElevated,
                    child: Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 14,
                        vertical: 10,
                      ),
                      decoration: BoxDecoration(
                        borderRadius: BorderRadius.circular(14),
                        border: Border.all(
                          color: c.done.withValues(alpha: 0.55),
                        ),
                      ),
                      child: Row(
                        children: [
                          Container(
                            width: 34,
                            height: 34,
                            decoration: BoxDecoration(
                              color: c.done.withValues(alpha: 0.16),
                              shape: BoxShape.circle,
                            ),
                            child: Icon(
                              parsed.video
                                  ? Icons.videocam_rounded
                                  : Icons.phone_in_talk_rounded,
                              size: 18,
                              color: c.done,
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: Column(
                              mainAxisSize: MainAxisSize.min,
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  incoming.title,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: UiType.textStyle(
                                    13,
                                    weight: FontWeight.w600,
                                    color: c.textStrong,
                                  ),
                                ),
                                if (incoming.body.isNotEmpty)
                                  Text(
                                    incoming.body,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      12,
                                      color: c.textMuted,
                                    ),
                                  ),
                              ],
                            ),
                          ),
                          const SizedBox(width: 8),
                          FilledButton.icon(
                            key: const ValueKey('workspace-incoming-call-join'),
                            style: FilledButton.styleFrom(
                              backgroundColor: c.done,
                              foregroundColor: c.onAccent,
                              visualDensity: VisualDensity.compact,
                            ),
                            onPressed: () => _joinIncomingCallNotification(
                              incoming,
                              video: parsed.video,
                            ),
                            icon: Icon(
                              parsed.video
                                  ? Icons.videocam_rounded
                                  : Icons.call_rounded,
                              size: 16,
                            ),
                            label: const Text('Join'),
                          ),
                          const SizedBox(width: 4),
                          IconButton(
                            key: const ValueKey(
                              'workspace-incoming-call-dismiss',
                            ),
                            tooltip: 'Dismiss',
                            visualDensity: VisualDensity.compact,
                            icon: Icon(
                              Icons.close,
                              size: 18,
                              color: c.textMuted,
                            ),
                            onPressed: () => activeSession
                                .dismissIncomingCallNotification(incoming.id),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            ),
          );
        },
      );

  Widget _buildDepartureRefusalBanner(String refusalMessage) => Positioned(
    top: 12,
    left: 16,
    right: 16,
    child: SafeArea(
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 640),
          child: Builder(
            builder: (context) {
              final c = UiColors.of(context);
              final tokens = UiTokens.of(context);
              return Material(
                key: const ValueKey('workspace-departure-refusal-banner'),
                elevation: 0,
                borderRadius: BorderRadius.circular(tokens.card),
                color: c.errorBg,
                child: Container(
                  decoration: BoxDecoration(
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.error.withValues(alpha: 0.35)),
                    boxShadow: UiShadows.md(c),
                  ),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 14,
                    vertical: 10,
                  ),
                  child: Row(
                    children: [
                      Icon(LucideIcons.triangleAlert, size: 16, color: c.error),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          refusalMessage,
                          style: UiType.textStyle(
                            13,
                            weight: FontWeight.w500,
                            color: c.textStrong,
                          ),
                        ),
                      ),
                      IconButton(
                        key: const ValueKey(
                          'workspace-departure-refusal-dismiss',
                        ),
                        tooltip: 'Dismiss',
                        icon: Icon(LucideIcons.x, size: 16, color: c.textMuted),
                        onPressed: () => _update(() => _departureRefusal = null),
                      ),
                    ],
                  ),
                ),
              );
            },
          ),
        ),
      ),
    ),
  );

  Widget _buildCommandPalette(UiThemeSeeds activeSeeds) => CommandPalette(
    apps: _session?.launcherApps ?? const [],
    onClose: () => _update(() => _paletteOpen = false),
    onJoinCall: () => unawaited(_promptJoinCall()),
    onLaunchApp: (appId) {
      if (appId == 'settings') {
        unawaited(_activate(WorkspaceAppActivation.settings()));
      } else {
        unawaited(
          _activate(
            WorkspaceAppActivation(application: appId, operation: 'open'),
          ),
        );
      }
    },
    onAskIno: (prompt) => unawaited(
      _activate(
        WorkspaceAppActivation(
          application: 'ino',
          operation: 'send',
          input: prompt,
        ),
      ),
    ),
    onCycleBarLayout: () {
      final next =
          BarLayout.values[(_barLayout.index + 1) % BarLayout.values.length];
      _update(() => _barLayout = next);
      if (_session case final session?) {
        unawaited(_persistBarLayout(session, next));
      }
    },
    activeDensity: activeSeeds.density,
    onSelectDensity: setOsDensity,
  );
}
