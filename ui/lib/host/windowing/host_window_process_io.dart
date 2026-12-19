import 'dart:io';

/// Spawns a secondary native window process using `Platform.resolvedExecutable`
/// with `--into-window-app=<appId>`, inheriting `INTOCHATOS_UI_BASE` and
/// `INTOCHAT_PRESENCE_TOKEN` so it attaches to the same running Kernel.
Future<bool> spawnSecondaryWindowProcess({
  required String appId,
  required String title,
  required String viewportUri,
}) async {
  try {
    final exe = Platform.resolvedExecutable;
    if (exe.isEmpty) return false;
    await Process.start(
      exe,
      <String>[
        '--into-window-app=$appId',
        '--into-window-title=$title',
        '--into-window-uri=$viewportUri',
      ],
      mode: ProcessStartMode.detached,
      environment: Platform.environment,
    );
    return true;
  } catch (_) {
    return false;
  }
}
