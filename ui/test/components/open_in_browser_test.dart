import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  test('only absolute http(s) addresses without credentials are openable', () {
    expect(isOpenableWebUrl(Uri.parse('https://mcpdemo-crm.munc.ly')), isTrue);
    expect(isOpenableWebUrl(Uri.parse('http://localhost:8080/x')), isTrue);
    expect(isOpenableWebUrl(Uri.parse('javascript:alert(1)')), isFalse);
    expect(isOpenableWebUrl(Uri.parse('file:///etc/passwd')), isFalse);
    expect(isOpenableWebUrl(Uri.parse('https://user:pw@crm.example')), isFalse);
    expect(isOpenableWebUrl(Uri.parse('/relative/path')), isFalse);
  });

  test(
    'an address that is not openable is refused before any launch',
    () async {
      expect(await openInBrowser('javascript:alert(1)'), isFalse);
      expect(await openInBrowser('not a url'), isFalse);
      await expectLater(
        openExternalUrl(Uri.parse('https://user:pw@crm.example')),
        throwsArgumentError,
      );
    },
  );
}
