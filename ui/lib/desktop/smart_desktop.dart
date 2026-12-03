import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

export 'app_catalog_launcher.dart';

/// Interactive Whiteboard Home Desk with 3D `WholeBrainScene` observatory
/// and draggable, resizable sticky-note Smart Cards with Pinning and Auto-Arrange.
class SmartDesktop extends StatefulWidget {
  const SmartDesktop({
    super.key,
    this.hasOpenWindows = false,
    this.stylePreset = IcStylePreset.warmPaper,
    this.barLayout = BarLayout.floatingGlass,
    this.tokensToday = 0,
    this.pendingSignalTitle,
    this.pendingSignalDetail,
    this.apps = const [],
    this.totalAppsCount,
    this.onLaunchApp,
    this.onOpenAllApps,
    this.onOpenPalette,
    this.onApproveSignal,
    this.onSelectPreset,
    this.onCycleBarLayout,
    this.onToggleDark,
    this.onAutoArrange,
    this.onToast,
    this.openCardIds,
    this.onOpenCard,
    this.onCloseCard,
    this.openAppIds = const {},
    this.workingAppIds = const {},
    this.brainDataSource,
    this.initialBrainMode = false,
  });

  final bool hasOpenWindows;

  /// Apps with an open window: their synapse to the brain carries a live pulse.
  final Set<String> openAppIds;

  /// Apps doing work right now: their synapse rolls a gold trail.
  final Set<String> workingAppIds;
  final IcStylePreset stylePreset;
  final BarLayout barLayout;
  final int tokensToday;
  final String? pendingSignalTitle;
  final String? pendingSignalDetail;
  final List<SmartAppTileSpec> apps;
  final int? totalAppsCount;
  final ValueChanged<String>? onLaunchApp;
  final VoidCallback? onOpenAllApps;
  final VoidCallback? onOpenPalette;
  final VoidCallback? onApproveSignal;
  final ValueChanged<IcStylePreset>? onSelectPreset;
  final VoidCallback? onCycleBarLayout;
  final VoidCallback? onToggleDark;
  final VoidCallback? onAutoArrange;
  final ValueChanged<String>? onToast;
  final List<String>? openCardIds;
  final ValueChanged<String>? onOpenCard;
  final ValueChanged<String>? onCloseCard;
  final BrainTelemetryDataSource? brainDataSource;
  final bool initialBrainMode;

  @override
  State<SmartDesktop> createState() => SmartDesktopState();
}

/// The desktop's live brain: the person's brain at the core and every app on
/// the dock around it (no sample neurons).
({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) desktopBrainTopology(
  List<SmartAppTileSpec> apps, {
  Set<String> open = const {},
  Set<String> working = const {},
}) => liveBrainTopology(
  core: const BrainNode3D(
    id: 'brain',
    label: 'Your Brain',
    uri: 'neuron://local/brain',
    kind: BrainNodeKind.assistant,
    position: (0.0, 0.0, 0.0),
    status: BrainNodeStatus.active,
    subtitle: 'Kernel',
    appId: 'ino',
  ),
  members: [
    for (final app in apps)
      BrainNode3D(
        id: app.id,
        label: app.name,
        uri: app.neuronUri,
        kind: _brainKindFor(app.category),
        position: (0.0, 0.0, 0.0),
        subtitle: app.category,
        appId: app.id,
      ),
  ],
  active: open,
  working: working,
);

BrainNodeKind _brainKindFor(String category) =>
    switch (category.toLowerCase()) {
      'intelligence' || 'social' => BrainNodeKind.assistant,
      'workspace' => BrainNodeKind.storage,
      'developer' => BrainNodeKind.compute,
      'system' => BrainNodeKind.workflow,
      _ => BrainNodeKind.app,
    };

class SmartDesktopState extends State<SmartDesktop> {
  static const List<String> cardOrder = [
    'launcher',
    'signal',
    'identity',
    'apps',
  ];

  static const Map<String, String> cardLabels = {
    'launcher': 'Ino Launcher',
    'signal': 'Live Signal',
    'identity': 'Theme & Identity',
    'apps': 'Smart Apps',
  };

  String _selectedNeuronId = 'brain';
  bool _initializedBounds = false;
  bool _widgetsMenuOpen = false;
  late bool _brainMode = widget.initialBrainMode;

  bool get isBrainMode => _brainMode;

  void setBrainMode(bool enabled) {
    if (_brainMode == enabled) return;
    setState(() => _brainMode = enabled);
  }

  final Map<String, Rect> _cardBounds = {};
  final Set<String> _pinnedCardIds = {};
  final Set<String> _localClosedCardIds = {};
  final Set<String> _localOpenedCardIds = {};

  Map<String, Rect> get cardBounds => Map.unmodifiable(_cardBounds);
  Set<String> get pinnedCardIds => Set.unmodifiable(_pinnedCardIds);

  List<String> get visibleCardIds {
    if (widget.openCardIds != null) {
      return [
        for (final id in cardOrder)
          if (widget.openCardIds!.contains(id)) id,
      ];
    }
    return [
      for (final id in cardOrder)
        if (!_localClosedCardIds.contains(id) ||
            _localOpenedCardIds.contains(id))
          id,
    ];
  }

  bool isCardPinned(String cardId) => _pinnedCardIds.contains(cardId);

  Rect? boundsForCard(String cardId) => _cardBounds[cardId];

  void closeCard(String cardId) {
    setState(() {
      _localClosedCardIds.add(cardId);
      _localOpenedCardIds.remove(cardId);
    });
    widget.onCloseCard?.call(cardId);
  }

  void openCard(String cardId) {
    setState(() {
      _localClosedCardIds.remove(cardId);
      _localOpenedCardIds.add(cardId);
    });
    widget.onOpenCard?.call(cardId);
  }

  void toggleCard(String cardId) {
    if (visibleCardIds.contains(cardId)) {
      closeCard(cardId);
    } else {
      openCard(cardId);
    }
  }

  void togglePinCard(String cardId) {
    setState(() {
      if (_pinnedCardIds.contains(cardId)) {
        _pinnedCardIds.remove(cardId);
      } else {
        _pinnedCardIds.add(cardId);
      }
    });
  }

  void _ensureInitialCardBounds(Size canvas) {
    if (_initializedBounds && _cardBounds.length == cardOrder.length) return;
    _initializedBounds = true;
    final rightX = math.max(404.0, canvas.width - 364.0);
    _cardBounds.putIfAbsent(
      'launcher',
      () => const Rect.fromLTWH(24, 58, 360, 224),
    );
    _cardBounds.putIfAbsent(
      'signal',
      () => const Rect.fromLTWH(24, 296, 360, 224),
    );
    _cardBounds.putIfAbsent(
      'identity',
      () => Rect.fromLTWH(rightX, 58, 340, 276),
    );
    _cardBounds.putIfAbsent('apps', () => Rect.fromLTWH(rightX, 348, 340, 252));
  }


  /// Neatly arranges all unpinned sticky-note cards into a clean grid while
  /// strictly locking the position (`Rect`) of any pinned card (`isPinned == true`).
  void autoArrangeWhiteboard(Size canvas) {
    _ensureInitialCardBounds(canvas);
    const startX = 24.0;
    const startY = 58.0;
    const colGap = 18.0;
    const rowGap = 16.0;
    const slotW = 356.0;
    const slotH = 248.0;

    final cols = math.max(
      1,
      ((canvas.width - startX * 2 + colGap) / (slotW + colGap)).floor(),
    );

    final lockedRects = <Rect>[
      for (final id in _pinnedCardIds)
        if (_cardBounds[id] != null) _cardBounds[id]!,
    ];

    setState(() {
      var slotIndex = 0;
      for (final id in cardOrder) {
        if (_pinnedCardIds.contains(id)) {
          // Pinned cards strictly keep their exact Rect.
          continue;
        }
        final current =
            _cardBounds[id] ?? const Rect.fromLTWH(24, 58, 356, 240);
        Rect candidate;
        while (true) {
          final col = slotIndex % cols;
          final row = slotIndex ~/ cols;
          final x = startX + col * (slotW + colGap);
          final y = startY + row * (slotH + rowGap);
          candidate = Rect.fromLTWH(x, y, current.width, current.height);
          slotIndex++;
          final overlapsPinned = lockedRects.any(
            (pinned) => pinned.inflate(6).overlaps(candidate),
          );
          if (!overlapsPinned || slotIndex > 32) break;
        }
        _cardBounds[id] = candidate;
      }
    });
    widget.onAutoArrange?.call();
    _toast('Auto-arranged unpinned whiteboard cards');
  }

  void _launch(String appId) {
    widget.onLaunchApp?.call(appId);
  }

  void _toggleThemeBrightness(BuildContext context, UiColors c) {
    if (widget.onToggleDark != null) {
      widget.onToggleDark!();
      return;
    }
    final controller = UiThemeSeedsController.maybeOf(context);
    if (controller != null) {
      final nextBrightness = c.isDark ? Brightness.light : Brightness.dark;
      controller.setSeeds(
        UiThemeSeeds.forPreset(
          controller.seeds.preset,
          brightness: nextBrightness,
        ),
      );
    }
  }

  void _toast(String msg) {
    if (widget.onToast != null) {
      widget.onToast!(msg);
    } else if (mounted) {
      showKitToast(context, msg);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final hasOpenWindows = widget.hasOpenWindows;

    return LayoutBuilder(
      builder: (context, constraints) {
        final canvas = Size(constraints.maxWidth, constraints.maxHeight);
        _ensureInitialCardBounds(canvas);
        final brain = desktopBrainTopology(
          widget.apps,
          open: widget.openAppIds,
          working: widget.workingAppIds,
        );
        final resolvedDataSource =
            widget.brainDataSource ??
            BrainSessionScope.readOf(context)?.brainTelemetry;
        final fallbackSnapshot = BrainVizSnapshot.fromLegacyTopology(
          nodes: brain.nodes,
          synapses: brain.synapses,
        );

        return Stack(
          clipBehavior: Clip.none,
          children: [
            // 1. Live Interactive 3D Whole-Brain Observatory Layer
            Positioned.fill(
              child: WholeBrainScene(
                key: const ValueKey('smart-desktop-whole-brain-scene'),
                dataSource: resolvedDataSource,
                initialSnapshot: fallbackSnapshot,
                selectedElementId: _selectedNeuronId,
                ambientOpacity: _brainMode
                    ? 1.0
                    : (hasOpenWindows ? 0.72 : 0.96),
                showHud: _brainMode || !hasOpenWindows,
                showTimeline: _brainMode,
                showInspector: _brainMode,
                onSelectNode: (node) {
                  setState(() => _selectedNeuronId = node.id);
                  if (!_brainMode) {
                    if (node.appId != null && node.appId!.isNotEmpty) {
                      _launch(node.appId == 'chat' ? 'ino' : node.appId!);
                    } else if (node.neuronUri.isNotEmpty) {
                      _toast('Neuron ${node.neuronUri}');
                    }
                  }
                },
              ),
            ),

            // 1b. Calm Homescreen Ino Voice Persona Card (1-click / Space to talk with Ino)
            if (!hasOpenWindows && !_brainMode)
              Positioned(
                left: 24,
                bottom: 88,
                width: 340,
                child: InoVoicePersonaCard(
                  onStartVoice: () => _launch('ino'),
                ),
              ),

            // 2. Whiteboard Desk Toolbar (Brain Mode + All Apps + Widgets + Auto-Arrange + Pin Status)
            Positioned(
              top: 12,
              right: 24,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.end,
                mainAxisSize: MainAxisSize.min,
                children: [
                  UiAcrylicSurface(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 6,
                    ),
                    borderRadius: BorderRadius.circular(
                      UiTokens.of(context).pill,
                    ),
                    shadows: UiShadows.md(c),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        UiMixButton.preset(
                          key: const ValueKey('whiteboard-brain-mode-btn'),
                          label: _brainMode ? 'Desk' : 'Brain',
                          compact: true,
                          style: _brainMode
                              ? UiMixButtonStyle.primary
                              : UiMixButtonStyle.secondary,
                          iconData: _brainMode
                              ? LucideIcons.layoutDashboard
                              : LucideIcons.brainCircuit,
                          onPressed: () => setBrainMode(!_brainMode),
                        ),
                        const SizedBox(width: 8),
                        UiMixButton.preset(
                          key: const ValueKey('whiteboard-theme-toggle-btn'),
                          label: c.isDark ? 'Dark' : 'Light',
                          compact: true,
                          style: UiMixButtonStyle.secondary,
                          iconData: c.isDark
                              ? LucideIcons.moon
                              : LucideIcons.sun,
                          onPressed: () => _toggleThemeBrightness(context, c),
                        ),
                        const SizedBox(width: 8),
                        if (widget.onOpenAllApps != null) ...[
                          UiMixButton.preset(
                            key: const ValueKey('whiteboard-all-apps-btn'),
                            label:
                                'All Apps (${widget.totalAppsCount ?? widget.apps.length})',
                            compact: true,
                            style: UiMixButtonStyle.primary,
                            iconData: LucideIcons.layoutGrid,
                            onPressed: widget.onOpenAllApps,
                          ),
                          const SizedBox(width: 8),
                        ],
                        if (!_brainMode) ...[
                          TagPill(
                            key: const ValueKey('whiteboard-pinned-pill'),
                            label: '${_pinnedCardIds.length} pinned',
                            tone: _pinnedCardIds.isNotEmpty
                                ? TagTone.done
                                : TagTone.neutral,
                            icon: _pinnedCardIds.isNotEmpty
                                ? LucideIcons.pin
                                : LucideIcons.pinOff,
                          ),
                          const SizedBox(width: 8),
                          UiMixButton.preset(
                            key: const ValueKey('whiteboard-widgets-btn'),
                            label: 'Widgets (${visibleCardIds.length})',
                            style: UiMixButtonStyle.secondary,
                            compact: true,
                            iconData: LucideIcons.stickyNote,
                            onPressed: () => setState(
                              () => _widgetsMenuOpen = !_widgetsMenuOpen,
                            ),
                          ),
                          const SizedBox(width: 8),
                          UiMixButton.preset(
                            key: const ValueKey('whiteboard-auto-arrange-btn'),
                            label: 'Auto-Arrange',
                            style: UiMixButtonStyle.secondary,
                            compact: true,
                            iconData: LucideIcons.layoutGrid,
                            onPressed: () => autoArrangeWhiteboard(canvas),
                          ),
                        ],
                      ],
                    ),
                  ),
                  if (_widgetsMenuOpen && !_brainMode) ...[
                    const SizedBox(height: 8),
                    UiAcrylicSurface(
                      key: const ValueKey('whiteboard-widgets-menu'),
                      padding: const EdgeInsets.all(10),
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).card,
                      ),
                      shadows: UiShadows.lg(c),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          for (final id in cardOrder)
                            Padding(
                              padding: const EdgeInsets.symmetric(vertical: 3),
                              child: UiMixButton.preset(
                                key: ValueKey('whiteboard-widget-toggle-$id'),
                                label: cardLabels[id] ?? id,
                                compact: true,
                                style: visibleCardIds.contains(id)
                                    ? UiMixButtonStyle.primary
                                    : UiMixButtonStyle.secondary,
                                iconData: visibleCardIds.contains(id)
                                    ? LucideIcons.check
                                    : LucideIcons.plus,
                                onPressed: () => toggleCard(id),
                              ),
                            ),
                        ],
                      ),
                    ),
                  ],
                ],
              ),
            ),

            // Sticky-note whiteboard cards removed in INT-3291 (replaced by Calm Homescreen in M5).
          ],
        );
      },
    );
  }

}
