import 'package:flutter/widgets.dart';

import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_panel.dart';
import '../../core/kit/ic_status.dart';

final class CallsStageScreen extends StatefulWidget {
  const CallsStageScreen({super.key});

  @override
  State<CallsStageScreen> createState() => _CallsStageScreenState();
}

final class _CallsStageScreenState extends State<CallsStageScreen> {
  bool _inCall = false;
  bool _muted = false;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Padding(
      padding: EdgeInsets.all(t.space.p20),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 520),
          child: IcPanel(
            title: 'Calls',
            subtitle: 'Audio & video rooms over IntoChat Cloud RTC or P2P Mesh',
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p14,
              children: [
                Align(
                  alignment: Alignment.centerLeft,
                  child: IcStatusPill(
                    label: _inCall
                        ? 'Connected · Room active'
                        : 'Ready to start a call',
                    tone: _inCall ? IcStatusTone.done : IcStatusTone.neutral,
                  ),
                ),
                Wrap(
                  spacing: t.space.p8,
                  runSpacing: t.space.p8,
                  children: [
                    IcButton(
                      label: _inCall ? 'Leave Call' : 'Start Audio Call',
                      icon: 'phone',
                      tone: _inCall
                          ? IcButtonTone.danger
                          : IcButtonTone.primary,
                      onPressed: () => setState(() => _inCall = !_inCall),
                    ),
                    if (_inCall)
                      IcButton(
                        label: _muted ? 'Unmute' : 'Mute',
                        tone: IcButtonTone.secondary,
                        onPressed: () => setState(() => _muted = !_muted),
                      ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
