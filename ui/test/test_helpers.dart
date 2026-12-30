import 'dart:ui' show Size;

import 'package:flutter_test/flutter_test.dart';

/// Configures [tester.view] to [size] at 1.0 DPR and resets it on teardown.
void configureTestView(WidgetTester tester, Size size) {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1.0;
  addTearDown(tester.view.reset);
}
