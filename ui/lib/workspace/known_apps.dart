import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// The app keys the shell can open a window for: the brain's installed apps
/// reported by the desktop catalog and apps endpoint. A view's `OpenWindow`
/// intent for any other app, except a folded one, is refused by the intent gate.
Set<String> knownAppsFor(Iterable<String> installed) => {
  for (final app in installed)
    if (app.trim().isNotEmpty) app.trim().toLowerCase(),
};

/// The intent gate's question: an installed app, or one folded into another
/// app's surface ([foldedApps]) that opens by id though the launcher hides it.
bool Function(String app) knowsAppIn(Set<String> known) =>
    (app) => known.contains(app.trim().toLowerCase()) || isFoldedApp(app);
