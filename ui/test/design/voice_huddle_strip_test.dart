import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets('VoiceHuddleStrip and InoVoicePersonaCard trigger callbacks', (
    tester,
  ) async {
    var askedIno = false;
    var startedVoice = false;

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Column(
            children: [
              VoiceHuddleStrip(
                participants: const ['You', '@jeff', '@ino'],
                isMuted: false,
                onToggleMute: () {},
                onPushToAskIno: () => askedIno = true,
                onLeave: () {},
              ),
              InoVoicePersonaCard(
                onStartVoice: () => startedVoice = true,
              ),
            ],
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('@jeff'), findsOneWidget);
    await tester.tap(find.byKey(const ValueKey('huddle-ask-ino')));
    expect(askedIno, isTrue);

    await tester.tap(find.byKey(const ValueKey('homescreen-ino-voice-card')));
    expect(startedVoice, isTrue);
  });
}
