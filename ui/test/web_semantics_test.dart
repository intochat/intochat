import 'package:flutter/semantics.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/shell/web_semantics.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  tearDown(resetWebSemanticsForTesting);

  group('ensureWebSemantics', () {
    test('does nothing and returns null when isWeb is false', () {
      var calls = 0;

      final handle = ensureWebSemantics(
        isWeb: false,
        ensureSemantics: () {
          calls++;
          return SemanticsBinding.instance.ensureSemantics();
        },
      );

      expect(handle, isNull);
      expect(calls, 0);
    });

    test('calls ensureSemantics only once and retains the handle on web', () {
      var calls = 0;
      SemanticsHandle? created;

      SemanticsHandle acquire() {
        calls++;
        return created = SemanticsBinding.instance.ensureSemantics();
      }

      final first = ensureWebSemantics(isWeb: true, ensureSemantics: acquire);
      final second = ensureWebSemantics(isWeb: true, ensureSemantics: acquire);

      expect(calls, 1);
      expect(first, isNotNull);
      expect(identical(first, created), isTrue);
      expect(identical(second, first), isTrue);
      expect(SemanticsBinding.instance.semanticsEnabled, isTrue);
    });

    test('activates SemanticsBinding.instance semantics on web by default', () {
      final handle = ensureWebSemantics(isWeb: true);

      expect(handle, isNotNull);
      expect(SemanticsBinding.instance.semanticsEnabled, isTrue);

      resetWebSemanticsForTesting();
      expect(SemanticsBinding.instance.semanticsEnabled, isFalse);
    });
  });
}
