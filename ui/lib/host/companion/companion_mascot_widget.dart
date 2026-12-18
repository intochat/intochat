import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/ino_orb_v2.dart';

/// Canonical logical size for the desktop companion overlay (`148×164`).
const Size kCompanionMascotSize = Size(148, 164);

/// Supported mascot identifiers.
const List<String> kCompanionMascotIds = <String>['ino', 'sizzy', 'yasya'];

/// Frameless transparent desktop companion widget (Option 3B):
/// animated mascot on top + sleek dark translucent floating pill
/// `[ ✎ Quick Ask / Chat | 🎙 Live Voice Waveform ]` directly underneath,
/// with free-drag + magnetic edge-snap, right-click context menu, and a live
/// `activeToolLabel` badge when `stateName == 'acting'`.
class CompanionMascotWidget extends StatefulWidget {
  const CompanionMascotWidget({
    super.key,
    this.mascotId = 'ino',
    this.stateName = 'idle',
    this.audioLevel = 0.0,
    this.activeToolLabel,
    this.onOpenChat,
    this.onStartVoice,
    this.onSwitchMascot,
    this.onSleep,
    this.onHideToTray,
    this.onOpenSettings,
    this.onDragDelta,
    this.onSnapToEdge,
  });

  final String mascotId;
  final String stateName;
  final double audioLevel;
  final String? activeToolLabel;
  final VoidCallback? onOpenChat;
  final VoidCallback? onStartVoice;
  final ValueChanged<String>? onSwitchMascot;
  final VoidCallback? onSleep;
  final VoidCallback? onHideToTray;
  final VoidCallback? onOpenSettings;
  final ValueChanged<Offset>? onDragDelta;
  final ValueChanged<Offset>? onSnapToEdge;

  /// Maps any 8-state companion string to the nearest [InoPersonaState].
  static InoPersonaState mapPersonaState(String stateName) =>
      switch (stateName) {
        'listening' => InoPersonaState.listening,
        'thinking' => InoPersonaState.thinking,
        'speaking' => InoPersonaState.speaking,
        'acting' => InoPersonaState.acting,
        'happy' => InoPersonaState.happy,
        'sleeping' => InoPersonaState.sleeping,
        'error' => InoPersonaState.error,
        _ => InoPersonaState.idle,
      };

  static bool isVoiceActiveState(String stateName) =>
      stateName == 'listening' ||
      stateName == 'thinking' ||
      stateName == 'acting' ||
      stateName == 'speaking';

  static String displayNameFor(String mascotId) => switch (mascotId) {
    'sizzy' => 'Sizzy',
    'yasya' => 'Yasya',
    _ => 'Ino',
  };

  @override
  State<CompanionMascotWidget> createState() => _CompanionMascotWidgetState();
}

class _CompanionMascotWidgetState extends State<CompanionMascotWidget> {
  bool _hovered = false;
  Offset _dragAccumulated = Offset.zero;

  double get _pillOpacity =>
      (_hovered || CompanionMascotWidget.isVoiceActiveState(widget.stateName))
      ? 1.0
      : 0.72;

  Future<void> _showContextMenu(Offset globalPosition) async {
    final selected = await showMenu<String>(
      context: context,
      position: RelativeRect.fromLTRB(
        globalPosition.dx,
        globalPosition.dy,
        globalPosition.dx + 1,
        globalPosition.dy + 1,
      ),
      items: <PopupMenuEntry<String>>[
        for (final id in kCompanionMascotIds)
          PopupMenuItem<String>(
            value: 'mascot:$id',
            child: Text(
              'Switch Mascot: ${CompanionMascotWidget.displayNameFor(id)}',
            ),
          ),
        const PopupMenuDivider(),
        const PopupMenuItem<String>(value: 'sleep', child: Text('Sleep')),
        const PopupMenuItem<String>(value: 'hide', child: Text('Hide to Tray')),
        const PopupMenuItem<String>(value: 'settings', child: Text('Settings')),
      ],
    );
    if (!mounted || selected == null) return;
    if (selected.startsWith('mascot:')) {
      widget.onSwitchMascot?.call(selected.substring('mascot:'.length));
      return;
    }
    switch (selected) {
      case 'sleep':
        widget.onSleep?.call();
      case 'hide':
        widget.onHideToTray?.call();
      case 'settings':
        widget.onOpenSettings?.call();
    }
  }

  void _handlePanUpdate(DragUpdateDetails details) {
    _dragAccumulated += details.delta;
    widget.onDragDelta?.call(details.delta);
  }

  void _handlePanEnd(DragEndDetails details) {
    final screenWidth = MediaQuery.maybeSizeOf(context)?.width ?? 1440.0;
    final snapX = _dragAccumulated.dx >= 0 ? screenWidth : 0.0;
    widget.onSnapToEdge?.call(Offset(snapX, _dragAccumulated.dy));
    _dragAccumulated = Offset.zero;
  }

  @override
  Widget build(BuildContext context) {
    final animDuration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 160),
    );
    final personaState = CompanionMascotWidget.mapPersonaState(
      widget.stateName,
    );
    final voiceActive = CompanionMascotWidget.isVoiceActiveState(
      widget.stateName,
    );
    final showToolBadge =
        widget.stateName == 'acting' &&
        (widget.activeToolLabel?.trim().isNotEmpty ?? false);

    return MouseRegion(
      key: const ValueKey('companion-mascot-hover-region'),
      onEnter: (_) => setState(() => _hovered = true),
      onExit: (_) => setState(() => _hovered = false),
      child: GestureDetector(
        key: const ValueKey('companion-mascot-root'),
        behavior: HitTestBehavior.translucent,
        onSecondaryTapDown: (d) => _showContextMenu(d.globalPosition),
        child: FittedBox(
          fit: BoxFit.scaleDown,
          alignment: Alignment.bottomCenter,
          child: SizedBox(
            width: kCompanionMascotSize.width,
            height: kCompanionMascotSize.height,
            child: Column(
              mainAxisAlignment: MainAxisAlignment.end,
              children: [
                if (showToolBadge)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 4),
                    child: _ToolActivityBadge(label: widget.activeToolLabel!),
                  ),
                Expanded(
                  child: GestureDetector(
                    behavior: HitTestBehavior.translucent,
                    onPanUpdate: _handlePanUpdate,
                    onPanEnd: _handlePanEnd,
                    child: Center(
                      child: Semantics(
                        label:
                            '${CompanionMascotWidget.displayNameFor(widget.mascotId)} Companion (${widget.stateName})',
                        child: GestureDetector(
                          key: const ValueKey('ino-companion-orb-button'),
                          onTap: widget.onOpenChat,
                          child: AnimatedScale(
                            duration: animDuration,
                            scale: widget.stateName == 'happy'
                                ? 1.06
                                : widget.stateName == 'sleeping'
                                ? 0.92
                                : 1.0,
                            child: Opacity(
                              opacity: widget.stateName == 'sleeping'
                                  ? 0.78
                                  : 1.0,
                              child: InoOrbV2(
                                mascot: MascotId.fromId(widget.mascotId),
                                personaState: personaState,
                                audioLevel: widget.audioLevel,
                                size: 88,
                              ),
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 6),
                AnimatedOpacity(
                  key: const ValueKey('companion-pill-opacity'),
                  duration: animDuration,
                  opacity: _pillOpacity,
                  child: _CompanionActionPill(
                    voiceActive: voiceActive,
                    audioLevel: widget.audioLevel,
                    onOpenChat: widget.onOpenChat,
                    onStartVoice: widget.onStartVoice,
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _ToolActivityBadge extends StatelessWidget {
  const _ToolActivityBadge({required this.label});

  final String label;

  @override
  Widget build(BuildContext context) {
    return Container(
      key: const ValueKey('companion-active-tool-badge'),
      constraints: const BoxConstraints(maxWidth: 140),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: const Color(0xD91A1A1D),
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: const Color(0x33FFFFFF)),
      ),
      child: Text(
        label,
        maxLines: 1,
        overflow: TextOverflow.ellipsis,
        style: UiType.textStyle(
          11,
          weight: FontWeight.w500,
          color: Colors.white,
        ),
      ),
    );
  }
}

class _CompanionActionPill extends StatelessWidget {
  const _CompanionActionPill({
    required this.voiceActive,
    required this.audioLevel,
    this.onOpenChat,
    this.onStartVoice,
  });

  final bool voiceActive;
  final double audioLevel;
  final VoidCallback? onOpenChat;
  final VoidCallback? onStartVoice;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: const ValueKey('companion-floating-pill'),
      height: 36,
      padding: const EdgeInsets.symmetric(horizontal: 6),
      decoration: BoxDecoration(
        color: const Color(0xD91A1A1D),
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: const Color(0x2EFFFFFF)),
        boxShadow: const [
          BoxShadow(
            color: Color(0x38000000),
            blurRadius: 12,
            offset: Offset(0, 4),
          ),
        ],
      ),
      child: Material(
        type: MaterialType.transparency,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            _PillButton(
              buttonKey: const ValueKey('companion-pill-chat'),
              tooltip: 'Quick Ask / Chat',
              onPressed: onOpenChat,
              child: const Icon(
                LucideIcons.pencil,
                size: 15,
                color: Colors.white,
              ),
            ),
            Container(
              width: 1,
              height: 16,
              margin: const EdgeInsets.symmetric(horizontal: 4),
              color: const Color(0x2EFFFFFF),
            ),
            _PillButton(
              buttonKey: const ValueKey('companion-pill-voice'),
              tooltip: 'Live Voice',
              onPressed: onStartVoice,
              child: _VoiceWaveformGlyph(
                active: voiceActive,
                audioLevel: audioLevel,
                activeColor: c.accent,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _PillButton extends StatelessWidget {
  const _PillButton({
    required this.buttonKey,
    required this.tooltip,
    required this.child,
    this.onPressed,
  });

  final Key buttonKey;
  final String tooltip;
  final Widget child;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    return Tooltip(
      message: tooltip,
      child: InkWell(
        key: buttonKey,
        borderRadius: BorderRadius.circular(999),
        onTap: onPressed,
        child: SizedBox(width: 36, height: 28, child: Center(child: child)),
      ),
    );
  }
}

class _VoiceWaveformGlyph extends StatelessWidget {
  const _VoiceWaveformGlyph({
    required this.active,
    required this.audioLevel,
    required this.activeColor,
  });

  final bool active;
  final double audioLevel;
  final Color activeColor;

  @override
  Widget build(BuildContext context) {
    final level = audioLevel.clamp(0.0, 1.0);
    final duration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 90),
    );
    final color = active ? activeColor : Colors.white;
    final heights = active
        ? <double>[6 + level * 6, 10 + level * 8, 8 + level * 6, 5 + level * 5]
        : const <double>[6, 11, 8, 5];

    return Row(
      key: const ValueKey('companion-voice-waveform'),
      mainAxisSize: MainAxisSize.min,
      children: [
        for (final h in heights)
          AnimatedContainer(
            duration: duration,
            width: 2.5,
            height: h,
            margin: const EdgeInsets.symmetric(horizontal: 1),
            decoration: BoxDecoration(
              color: color,
              borderRadius: BorderRadius.circular(2),
            ),
          ),
      ],
    );
  }
}
