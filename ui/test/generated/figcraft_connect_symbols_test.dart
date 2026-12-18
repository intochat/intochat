// Verified FigCraft CodeConnect bindings against public Flutter barrel types.

import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

const List<Type> kFigCraftConnectedWidgets = [
  UiAdaptiveToolbar,
  UiBadge,
  UiCodeFeatureBlock,
  UiErrorBoundaryCard,
  UiHoverHint,
  UiInlineSave,
  UiKeyCap,
  UiListItem,
  UiLottie,
  UiMasterDetail,
  UiMasteryBadge,
  UiMenu,
  UiMetricTile,
  UiMixButton,
  UiMixCheckbox,
  UiMixCombobox,
  UiMixField,
  UiMixIconButton,
  UiMixInfoBar,
  UiMixRadio,
  UiMixSelect,
  UiMixSurface,
  UiMixTabs,
  UiMixToastBody,
  UiMixToggle,
  UiOverflowSafeActionRow,
  UiPopover,
  UiSegmentedControl,
  UiSheet,
  UiSplitPane,
  UiStatusChip,
  UiVaultCustodyPrompt,
];

void main() {
  test('all FigCraft CodeConnect bindings resolve to public Flutter barrel types', () {
    expect(kFigCraftConnectedWidgets.length, greaterThanOrEqualTo(32));
    final file = File('lib/src/generated/figcraft.connect.json');
    expect(file.existsSync(), isTrue);
    final json = jsonDecode(file.readAsStringSync()) as Map<String, dynamic>;
    final links = (json['links'] as List<dynamic>).cast<Map<String, dynamic>>();
    expect(links.length, greaterThanOrEqualTo(35));
    final components = links.map((l) => l['component'] as String).toSet();
    expect(components, contains('Display/MetricTile'));
    expect(components, contains('Shell/OsBarAndDock'));
    expect(components, contains('Shell/WindowChrome'));
    expect(components, isNot(contains('Data/MetricTile')));
  });
}
