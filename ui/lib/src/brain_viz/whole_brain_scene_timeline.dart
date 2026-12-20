part of 'whole_brain_scene.dart';

extension _WholeBrainSceneTimeline on WholeBrainSceneState {
  Widget _buildTimelineScrubber(UiColors c, UiTokens tokens) {
    return UiAcrylicSurface(
      key: const ValueKey('whole-brain-timeline-scrubber'),
      radius: tokens.card,
      shadows: UiShadows.md(c),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
      child: Row(
        children: [
          InkWell(
            key: const ValueKey('whole-brain-live-badge'),
            borderRadius: BorderRadius.circular(tokens.pill),
            onTap: _jumpToLive,
            child: TagPill(
              label: _isLive
                  ? 'LIVE'
                  : '${_scrubOffsetSec.toStringAsFixed(0)}s',
              tone: _isLive ? TagTone.done : TagTone.working,
              icon: _isLive ? LucideIcons.radio : LucideIcons.history,
            ),
          ),
          const SizedBox(width: 8),
          IconButton(
            key: const ValueKey('whole-brain-play-pause'),
            onPressed: () {
              _rebuild(() {
                _isPlaying = !_isPlaying;
              });
            },
            icon: Icon(
              _isPlaying ? LucideIcons.pause : LucideIcons.play,
              size: 15,
              color: c.textStrong,
            ),
            visualDensity: VisualDensity.compact,
            tooltip: _isPlaying ? 'Pause' : 'Play',
          ),
          Expanded(
            child: SliderTheme(
              data: SliderTheme.of(context).copyWith(
                trackHeight: 3,
                thumbShape: const RoundSliderThumbShape(enabledThumbRadius: 6),
                overlayShape: const RoundSliderOverlayShape(overlayRadius: 12),
                activeTrackColor: c.accent,
                inactiveTrackColor: c.borderHairline,
                thumbColor: _isLive ? c.done : c.working,
              ),
              child: Slider(
                key: const ValueKey('whole-brain-scrubber-slider'),
                min: -60.0,
                max: 0.0,
                value: _scrubOffsetSec.clamp(-60.0, 0.0),
                onChanged: (value) {
                  _rebuild(() {
                    _scrubOffsetSec = value;
                    _isLive = value >= -0.25;
                    if (!_isLive) {
                      _isPlaying = false;
                      _evaluateScrubbedPulses();
                    } else {
                      _jumpToLive();
                    }
                  });
                },
              ),
            ),
          ),
          const SizedBox(width: 8),
          ListenableBuilder(
            listenable: _camera,
            builder: (_, _) => Text(
              '${_camera.zoom.toStringAsFixed(2)}x',
              style: UiType.tabularStyle(12, color: c.textMuted),
            ),
          ),
          const SizedBox(width: 6),
          _ScrubberBtn(
            key: const ValueKey('whole-brain-zoom-out'),
            icon: LucideIcons.zoomOut,
            tooltip: 'Zoom out',
            onTap: () => _camera.zoomBy(0.82),
          ),
          const SizedBox(width: 4),
          _ScrubberBtn(
            key: const ValueKey('whole-brain-zoom-in'),
            icon: LucideIcons.zoomIn,
            tooltip: 'Zoom in',
            onTap: () => _camera.zoomBy(1.22),
          ),
          const SizedBox(width: 4),
          _ScrubberBtn(
            key: const ValueKey('whole-brain-reset-camera'),
            icon: LucideIcons.rotateCcw,
            tooltip: 'Reset camera',
            onTap: () {
              _rotationPausedByUser = false;
              _camera.reset(zoom: widget.initialZoom);
            },
          ),
        ],
      ),
    );
  }
}

class _ScrubberBtn extends StatelessWidget {
  const _ScrubberBtn({
    super.key,
    required this.icon,
    required this.tooltip,
    required this.onTap,
  });

  final IconData icon;
  final String tooltip;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Tooltip(
      message: tooltip,
      child: InkWell(
        borderRadius: const BorderRadius.all(Radius.circular(999)),
        onTap: onTap,
        child: Container(
          width: 26,
          height: 26,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            shape: BoxShape.circle,
            border: Border.all(color: c.borderHairline),
          ),
          child: Icon(icon, size: 13, color: c.textMuted),
        ),
      ),
    );
  }
}
