import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/nodes/controls/form_view.dart'
    show secretStoreFailureText;

const _props = {
  'fields': [
    {'key': 'name', 'label': 'Display name', 'kind': 'Text'},
    {'key': 'bio', 'label': 'Bio', 'kind': 'Multiline'},
    {'key': 'id', 'label': 'Account id', 'value': 'ada-1', 'isReadOnly': true},
    {'key': 'token', 'label': 'API key', 'kind': 'Secret'},
  ],
  'submitLabel': 'Save',
  'isEnabled': true,
};

/// One call of the context's secret store: what the vault was handed.
typedef _Stored = ({String name, String label, String value});

Future<List<Map<String, dynamic>>> _pump(
  WidgetTester tester,
  Map<String, dynamic> props, {
  List<_Stored>? stored,
}) async {
  final sent = <Map<String, dynamic>>[];
  await tester.pumpWidget(
    MaterialApp(
      theme: UiTheme.intochat(Brightness.light),
      home: Scaffold(
        body: SingleChildScrollView(
          child: NodeRenderer.render(
            const FormViewNode(
              key: 'profile',
              values: [
                FormValue(key: 'name', value: 'Ada'),
                FormValue(key: 'bio', value: 'Engineer'),
              ],
            ),
            NodeContext(
              view: 'local/apps/settings/view',
              generation: 1,
              actNeuron: 'local/apps/settings',
              childPath: 'profile',
              childProps: props,
              send: (event) async {
                sent.add(event.toJson());
                return {'delivered': true};
              },
              storeSecret: stored == null
                  ? null
                  : (name, label, value) async {
                      stored.add((name: name, label: label, value: value));
                      return 'secret://ada/${stored.length}';
                    },
            ),
          ),
        ),
      ),
    ),
  );
  return sent;
}

Map<String, dynamic> _args(Map<String, dynamic> event) =>
    Map<String, dynamic>.from(event['args'] as Map);

void main() {
  testWidgets('typing sends nothing; Submit sends every editable value once', (
    tester,
  ) async {
    final sent = await _pump(tester, _props);

    expect(find.text('Ada'), findsOneWidget);
    await tester.enterText(
      find.byKey(const ValueKey('form_field_bio')),
      'Pilot',
    );
    await tester.pump();
    expect(sent, isEmpty);

    await tester.tap(find.byKey(const ValueKey('form_submit')));
    await tester.pumpAndSettle();

    expect(sent, hasLength(1));
    expect(sent.single['signal'], 'control.submit');
    expect(sent.single['target'], 'profile');
    expect(_args(sent.single), {
      'values': {'name': 'Ada', 'bio': 'Pilot'},
      'secretRefs': <String, String>{},
    });
  });

  testWidgets(
    'a typed secret goes to the vault only; Submit carries its reference',
    (tester) async {
      final stored = <_Stored>[];
      final sent = await _pump(tester, _props, stored: stored);

      await tester.enterText(
        find.byKey(const ValueKey('form_field_token')),
        'sk-live-123',
      );
      await tester.pump();
      expect(stored, isEmpty);
      expect(sent, isEmpty);

      await tester.tap(find.byKey(const ValueKey('form_submit')));
      await tester.pumpAndSettle();

      expect(stored, hasLength(1));
      expect(stored.single.value, 'sk-live-123');
      expect(stored.single.label, 'API key');
      expect(sent, hasLength(1));
      expect(_args(sent.single), {
        'values': {'name': 'Ada', 'bio': 'Engineer'},
        'secretRefs': {'token': 'secret://ada/1'},
      });
      expect(sent.single.toString(), isNot(contains('sk-live-123')));
      // The typed secret is not kept on screen after it is stored.
      expect(find.text('sk-live-123'), findsNothing);
    },
  );

  testWidgets('an empty secret field is left out of the submit', (
    tester,
  ) async {
    final stored = <_Stored>[];
    final sent = await _pump(tester, _props, stored: stored);

    await tester.tap(find.byKey(const ValueKey('form_submit')));
    await tester.pumpAndSettle();

    expect(stored, isEmpty);
    expect(_args(sent.single)['secretRefs'], isEmpty);
  });

  testWidgets('a failed vault store submits nothing and keeps the text', (
    tester,
  ) async {
    final sent = <Map<String, dynamic>>[];
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.intochat(Brightness.light),
        home: Scaffold(
          body: SingleChildScrollView(
            child: NodeRenderer.render(
              const FormViewNode(key: 'profile', values: []),
              NodeContext(
                view: 'local/apps/settings/view',
                actNeuron: 'local/apps/settings',
                childPath: 'profile',
                childProps: _props,
                send: (event) async {
                  sent.add(event.toJson());
                  return {'delivered': true};
                },
                storeSecret: (name, label, value) async =>
                    throw StateError('vault down'),
              ),
            ),
          ),
        ),
      ),
    );

    await tester.enterText(
      find.byKey(const ValueKey('form_field_token')),
      'sk-live-123',
    );
    await tester.tap(find.byKey(const ValueKey('form_submit')));
    await tester.pumpAndSettle();

    expect(sent, isEmpty);
    expect(find.text('Secret not stored: vault down'), findsOneWidget);
  });

  test('a guest brain refusal asks the person to save their brain', () {
    final text = secretStoreFailureText(
      UiRequestException(
        'POST',
        '/secrets/try-1',
        428,
        '{"requiresClaim":true}',
      ),
    );
    expect(text, contains('Save My Brain'));
    expect(
      secretStoreFailureText(
        UiRequestException(
          'POST',
          '/secrets/x',
          500,
          '{"detail":"vault sealed"}',
        ),
      ),
      'Secret not stored: vault sealed',
    );
  });

  testWidgets('without a secret store the secret field is drawn disabled', (
    tester,
  ) async {
    await _pump(tester, _props);

    expect(find.text('API key'), findsOneWidget);
    final field = tester.widget<UiMixField>(
      find.ancestor(
        of: find.byKey(const ValueKey('form_field_token')),
        matching: find.byType(UiMixField),
      ),
    );
    expect(field.enabled, isFalse);
  });

  testWidgets('a controlled field draws the parent value', (tester) async {
    await _pump(tester, {
      ..._props,
      'fields': [
        {'key': 'name', 'label': 'Display name', 'value': 'Grace'},
      ],
    });

    expect(find.text('Grace'), findsOneWidget);
    expect(find.text('Ada'), findsNothing);
  });

  testWidgets('disabled props send nothing', (tester) async {
    final sent = await _pump(tester, {..._props, 'isEnabled': false});

    await tester.tap(find.byKey(const ValueKey('form_submit')));
    await tester.pumpAndSettle();

    expect(sent, isEmpty);
  });
}
