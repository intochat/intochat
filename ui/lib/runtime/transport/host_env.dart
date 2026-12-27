import 'package:flutter/foundation.dart' show kIsWeb;

import 'env_stub.dart' if (dart.library.io) 'env_io.dart' as env;

final class IntoChatOSHostEnv {
  static String? cliPresenceToken;
  static String? cliWindowApp;
  static String? cliWindowKind;
  static String? cliWindowTitle;
  static String? cliWindowUri;
  static String? cliFrameDumpPath;

  static void setCliArguments(List<String> args) {
    cliPresenceToken = _parseOption(args, '--presence-token');
    cliWindowApp = _parseOption(args, '--into-window-app');
    cliWindowKind = _parseOption(args, '--into-window-kind');
    cliWindowTitle = _parseOption(args, '--into-window-title');
    cliWindowUri = _parseOption(args, '--into-window-uri');
    cliFrameDumpPath = _parseOption(args, '--into-frame-dump');
  }

  static Future<void> writeFrameDump(String path, List<int> bytes) =>
      env.writeRawFrameAtomic(path, bytes);

  static bool get isCompanionOrbWindow =>
      cliWindowKind?.trim().toLowerCase() == 'orb' ||
      (kIsWeb && Uri.base.queryParameters['kind'] == 'orb');

  static bool get isStandaloneConsoleWindow =>
      cliWindowKind?.trim().toLowerCase() == 'console' ||
      (kIsWeb && Uri.base.queryParameters['kind'] == 'console');

  static bool get isTrayFlyoutWindow =>
      cliWindowKind?.trim().toLowerCase() == 'tray' ||
      (kIsWeb && Uri.base.queryParameters['kind'] == 'tray');

  static bool get isSecureWindow =>
      cliWindowKind?.trim().toLowerCase() == 'secure' ||
      (kIsWeb && Uri.base.queryParameters['kind'] == 'secure');

  static String? get windowApp {
    final cli = cliWindowApp?.trim();
    if (cli != null && cli.isNotEmpty) return cli;
    if (kIsWeb) {
      final q = Uri.base.queryParameters['app']?.trim();
      if (q != null && q.isNotEmpty) return q;
    }
    return null;
  }

  static String? resolvePresenceToken({Map<String, String>? processEnv}) {
    if (cliPresenceToken != null && cliPresenceToken!.isNotEmpty) {
      return cliPresenceToken;
    }
    if (kIsWeb) {
      final q = Uri.base.queryParameters['presence_token']?.trim();
      if (q != null && q.isNotEmpty) return q;
    }
    const fromDefine = String.fromEnvironment('INTOCHAT_PRESENCE_TOKEN');
    if (fromDefine.isNotEmpty) return fromDefine;
    final p = processEnv ?? env.readProcessEnvironment();
    final fromEnv = p['INTOCHAT_PRESENCE_TOKEN']?.trim();
    if (fromEnv != null && fromEnv.isNotEmpty) return fromEnv;
    return env.readLocalPresenceTokenFile(processEnv: p);
  }

  static Uri resolveBaseUri({Map<String, String>? processEnv}) {
    const fromDefine = String.fromEnvironment('INTOCHATOS_UI_BASE');
    if (fromDefine.isNotEmpty) return Uri.parse(fromDefine);
    final p = processEnv ?? env.readProcessEnvironment();
    final fromEnv = p['INTOCHATOS_UI_BASE']?.trim();
    if (fromEnv != null && fromEnv.isNotEmpty) return Uri.parse(fromEnv);
    if (kIsWeb) return Uri.base.replace(path: '', query: '', fragment: '');
    return Uri.parse('http://localhost:5310');
  }

  static String? _parseOption(List<String> args, String flag) {
    final prefix = '$flag=';
    for (var i = 0; i < args.length; i++) {
      final arg = args[i];
      if (arg.startsWith(prefix)) {
        final v = arg.substring(prefix.length).trim();
        if (v.isNotEmpty) return v;
      } else if (arg == flag && i + 1 < args.length) {
        final v = args[i + 1].trim();
        if (v.isNotEmpty) return v;
      }
    }
    return null;
  }
}
