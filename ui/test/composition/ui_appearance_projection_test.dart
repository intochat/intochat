import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/composition/ui_appearance_projection.dart';

void main() {
  test('UiAppearanceProjection projects settings json and resets cleanly', () {
    final projection = UiAppearanceProjection();
    expect(projection.value, kDefaultUiAppearance);

    var notifications = 0;
    projection.addListener(() => notifications++);

    projection.applySettingsJson({
      'composerSubmitLabel': 'Send Now',
      'variables': [
        {'key': 'ui.accent', 'value': 'cobalt'},
        {'key': 'ui.radius', 'value': 'tight'},
        {'key': 'ui.motion', 'value': 'reduced'},
      ],
    });

    expect(projection.value.accent, 'cobalt');
    expect(projection.value.radius, 'tight');
    expect(projection.value.motion, 'reduced');
    expect(projection.value.composerSubmitLabel, 'Send Now');
    expect(notifications, 1);

    projection.applySettingsJson({
      'composerSubmitLabel': 'Send Now',
      'variables': [
        {'key': 'ui.accent', 'value': 'cobalt'},
        {'key': 'ui.radius', 'value': 'tight'},
        {'key': 'ui.motion', 'value': 'reduced'},
      ],
    });
    expect(notifications, 1);

    projection.reset();
    expect(projection.value, kDefaultUiAppearance);
    expect(notifications, 2);
  });
}
