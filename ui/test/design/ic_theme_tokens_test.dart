import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  test('WarmPaper and ObsidianInk palettes expose sovereign tokens', () {
    final light = IcThemeData.warmPaper();
    final dark = IcThemeData.obsidianInk();

    expect(light.brightness, Brightness.light);
    expect(light.colors.canvas, const Color(0xFFFBFAF7));
    expect(light.colors.accent, const Color(0xFF1F5EFF));
    expect(dark.brightness, Brightness.dark);
    expect(dark.colors.canvas, const Color(0xFF17140F));
    expect(dark.colors.accent, const Color(0xFF4B7DFF));
    expect(light.type.code.fontFamily, 'Inter');
    expect(light.type.display.fontFamily, 'InterDisplay');
  });
}
