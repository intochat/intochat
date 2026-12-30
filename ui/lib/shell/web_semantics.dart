import 'package:flutter/foundation.dart' show kIsWeb, visibleForTesting;
import 'package:flutter/semantics.dart';

SemanticsHandle? _retainedWebSemanticsHandle;

/// Enables Flutter Web semantics on startup and retains a single
/// [SemanticsHandle] for the lifetime of the application.
///
/// No-op outside web builds unless [isWeb] is overridden in tests.
SemanticsHandle? ensureWebSemantics({
  bool isWeb = kIsWeb,
  SemanticsHandle Function()? ensureSemantics,
}) {
  if (!isWeb) {
    return null;
  }
  return _retainedWebSemanticsHandle ??=
      (ensureSemantics ?? SemanticsBinding.instance.ensureSemantics)();
}

/// Disposes and clears the retained web [SemanticsHandle] between tests.
@visibleForTesting
void resetWebSemanticsForTesting() {
  _retainedWebSemanticsHandle?.dispose();
  _retainedWebSemanticsHandle = null;
}
