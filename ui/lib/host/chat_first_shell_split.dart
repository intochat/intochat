part of 'chat_first_shell.dart';

class _SplitPaneFrame extends StatelessWidget {
  const _SplitPaneFrame({
    required this.projection,
    required this.session,
    required this.router,
    required this.showPopOut,
    required this.onPopOut,
    required this.onClose,
  });

  final DesktopWindowProjection projection;
  final BrainSessionController session;
  final ShellActivationRouter router;
  final bool showPopOut;
  final VoidCallback onPopOut;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      key: const ValueKey('host-workspace-split-pane'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 14),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  projection.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              if (showPopOut)
                TextButton.icon(
                  key: const ValueKey('host-split-pop-out'),
                  onPressed: onPopOut,
                  icon: Icon(
                    LucideIcons.arrowUpRight,
                    size: 14,
                    color: c.accent,
                  ),
                  label: Text(
                    'Pop Out',
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.accent,
                    ),
                  ),
                ),
              IconButton(
                key: const ValueKey('host-split-close'),
                tooltip: 'Close split pane',
                icon: Icon(LucideIcons.x, size: 16, color: c.textMuted),
                onPressed: onClose,
              ),
            ],
          ),
        ),
        Expanded(
          child: AppSurfaceFactory.build(
            windowId: projection.id,
            appId: projection.appId,
            viewportUri: projection.viewportUri,
            session: session,
            router: router,
            onLaunchApp: (appId, {openInput}) =>
                unawaited(router.launchOrFocusApp(appId, openInput: openInput)),
            keyPrefix: 'host-split',
          ),
        ),
      ],
    );
  }
}
