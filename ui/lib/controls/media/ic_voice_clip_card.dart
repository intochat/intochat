import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

const _defaultWaveform = <double>[
  0.35,
  0.65,
  0.45,
  0.90,
  0.55,
  1.0,
  0.70,
  0.40,
  0.85,
  0.60,
  0.75,
  0.50,
  0.65,
  0.30,
];

/// Voice clip / audio waveform card (UI Kit V8 Page 08).
final class IcVoiceClipCard extends StatelessWidget {
  const IcVoiceClipCard({
    super.key,
    required this.durationLabel,
    this.transcriptExcerpt,
    this.onPlay,
    this.progress = 0.45,
    this.waveform,
  });

  final String durationLabel;
  final String? transcriptExcerpt;
  final VoidCallback? onPlay;
  final double progress;
  final List<double>? waveform;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final bars = waveform != null && waveform!.isNotEmpty
        ? waveform!
        : _defaultWaveform;
    final playedBars = (bars.length * progress.clamp(0.0, 1.0)).round();

    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: t.space.p8,
        children: [
          Text(
            transcriptExcerpt?.isNotEmpty == true
                ? transcriptExcerpt!
                : 'Voice note',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: t.type.bodyStrong.copyWith(fontSize: 12),
          ),
          Row(
            spacing: t.space.p10,
            children: [
              NakedButton(
                onPressed: onPlay,
                semanticLabel: 'Play voice clip',
                builder: (_, state, _) => Container(
                  width: 28,
                  height: 28,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: state.isHovered
                        ? t.colors.accentHover
                        : t.colors.accent,
                    shape: BoxShape.circle,
                    boxShadow: state.isFocused ? t.focusRing : const [],
                  ),
                  child: IcIcon(
                    name: 'play',
                    size: 13,
                    color: t.colors.contrastWell,
                  ),
                ),
              ),
              Expanded(
                child: SizedBox(
                  height: 24,
                  child: Row(
                    mainAxisAlignment: MainAxisAlignment.spaceBetween,
                    crossAxisAlignment: CrossAxisAlignment.center,
                    children: [
                      for (var i = 0; i < bars.length; i++)
                        Container(
                          width: 3,
                          height: (bars[i].clamp(0.2, 1.0) * 22).clamp(
                            5.0,
                            22.0,
                          ),
                          decoration: BoxDecoration(
                            color: i < playedBars
                                ? t.colors.accent
                                : t.colors.ink,
                            borderRadius: BorderRadius.circular(t.radii.bar),
                          ),
                        ),
                    ],
                  ),
                ),
              ),
              Text(
                durationLabel,
                style: t.type.codeInline.copyWith(
                  fontSize: 11,
                  color: t.colors.inkMuted,
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
