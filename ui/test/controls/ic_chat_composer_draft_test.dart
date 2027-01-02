import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

void main() {
  final sent = <String>[];

  Future<void> pumpDraft(
    WidgetTester tester, {
    String? value,
    required int revision,
  }) async {
    await tester.pumpWidget(
      Directionality(
        textDirection: TextDirection.ltr,
        child: IcTheme(
          data: IcThemeData.warmPaper(),
          child: IcChatComposer(
            value: value,
            draftRevision: revision,
            onSubmit: sent.add,
          ),
        ),
      ),
    );
    await tester.pump();
  }

  String boxText(WidgetTester tester) => tester
      .widget<IcEditableText>(find.byType(IcEditableText))
      .controller
      .text;

  setUp(sent.clear);

  testWidgets('dictated words land in the box and only Enter sends them', (
    tester,
  ) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad', revision: 1);
    expect(boxText(tester), 'Call Vlad');
    expect(sent, isEmpty);

    await tester.testTextInput.receiveAction(TextInputAction.done);
    await tester.pump();
    expect(sent, ['Call Vlad']);
    expect(boxText(tester), isEmpty);
  });

  testWidgets('a second dictation adds only its own words', (tester) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad', revision: 1);
    await pumpDraft(tester, value: 'Call Vlad\nand Ana', revision: 2);
    expect(boxText(tester), 'Call Vlad\nand Ana');
  });

  testWidgets('a second dictation keeps what the person corrected', (
    tester,
  ) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Flat', revision: 1);
    await tester.enterText(find.byType(IcEditableText), 'Call Vlad');
    await pumpDraft(tester, value: 'Call Flat\nand Ana', revision: 2);
    expect(boxText(tester), 'Call Vlad\nand Ana');
  });

  testWidgets('words the person deleted do not come back', (tester) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad', revision: 1);
    await tester.enterText(find.byType(IcEditableText), '');
    await pumpDraft(tester, value: 'Call Vlad\nand Ana', revision: 2);
    expect(boxText(tester), 'and Ana');
  });

  testWidgets('dictated words are added even when the box has them already', (
    tester,
  ) async {
    await pumpDraft(tester, revision: 0);
    await tester.enterText(find.byType(IcEditableText), 'I think so');
    await pumpDraft(tester, value: 'so', revision: 1);
    expect(boxText(tester), 'I think so\nso');
  });

  testWidgets(
    'a late view changes nothing, nor does the newest view after it',
    (tester) async {
      await pumpDraft(tester, revision: 0);
      await pumpDraft(tester, value: 'Call Vlad', revision: 1);
      await pumpDraft(tester, value: 'Call Vlad\nand Ana', revision: 2);
      await tester.enterText(find.byType(IcEditableText), 'Call Vlad and Anna');

      await pumpDraft(tester, value: 'Call Vlad', revision: 1);
      expect(boxText(tester), 'Call Vlad and Anna');
      await pumpDraft(tester, value: 'Call Vlad\nand Ana', revision: 2);
      expect(boxText(tester), 'Call Vlad and Anna');

      await pumpDraft(tester, value: 'Call Vlad', revision: 1);
      await pumpDraft(tester, value: 'Call Vlad\nand Ana\ntoday', revision: 3);
      expect(boxText(tester), 'Call Vlad and Anna\ntoday');
    },
  );

  testWidgets('a late view from before the first draft repeats nothing', (
    tester,
  ) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad', revision: 1);
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad', revision: 1);
    expect(boxText(tester), 'Call Vlad');

    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad\nand Ana', revision: 2);
    expect(boxText(tester), 'Call Vlad\nand Ana');
  });

  testWidgets('after a kernel restart the count starts at 0 and words are '
      'still added', (tester) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Call Vlad', revision: 1);
    await pumpDraft(tester, value: 'Call Vlad\nand Ana', revision: 2);

    await pumpDraft(tester, revision: 0);
    expect(boxText(tester), 'Call Vlad\nand Ana');
    await pumpDraft(tester, value: 'today', revision: 1);
    await pumpDraft(tester, value: 'today\nat noon', revision: 2);
    expect(boxText(tester), 'Call Vlad\nand Ana\ntoday\nat noon');
  });

  testWidgets('after a send and a restart the same words can be said again', (
    tester,
  ) async {
    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Yes', revision: 1);
    await tester.testTextInput.receiveAction(TextInputAction.done);
    await pumpDraft(tester, revision: 1);
    expect(boxText(tester), isEmpty);

    await pumpDraft(tester, revision: 0);
    await pumpDraft(tester, value: 'Yes', revision: 1);
    expect(boxText(tester), 'Yes');
  });
}
