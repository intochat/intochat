import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:http/http.dart' as http;

import 'process_environment_stub.dart'
    if (dart.library.io) 'process_environment_io.dart'
    as process_env;
import 'runtime_surface_io.dart'
    if (dart.library.js_interop) 'runtime_surface_web.dart'
    as surface;
import 'served_config_io.dart'
    if (dart.library.js_interop) 'served_config_web.dart'
    as served;

enum ShellMode { hostOs, sovereignBareMetal }

abstract final class IntoChatOSHostEnv {
  static const uiBaseVariable = 'INTOCHATOS_UI_BASE';
  static const shellVariable = 'INTOCHATOS_SHELL';
  static const defaultShellName = 'desk';
  static const chatVariable = 'INTOCHATOS_CHAT';
  static const defaultChatName = 'main';
  static const presenceTokenVariable = 'INTOCHAT_PRESENCE_TOKEN';
  static const presenceHeaderName = 'X-IntoChat-Presence';
  static const kernelUdsVariable = 'INTOCHAT_KERNEL_UDS';
  static const sovereignDrmVariable = 'INTOCHAT_SOVEREIGN_DRM';
  static const shellRuntimeDirVariable = 'INTOCHAT_SHELL_RUNTIME_DIR';
  static const shellConfigDirVariable = 'INTOCHAT_SHELL_CONFIG_DIR';
  static const defaultSovereignRuntimeDir = '/run/intochat/shell';
  static const defaultSovereignConfigDir = '/var/lib/intochat/shell';
  static const hostProcessVariables = {
    uiBaseVariable,
    shellVariable,
    chatVariable,
    presenceTokenVariable,
    kernelUdsVariable,
    sovereignDrmVariable,
  };

  static bool isSovereignBareMetal({Map<String, String>? processEnvironment}) {
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final drm = process[sovereignDrmVariable]?.trim().toLowerCase() ?? '';
    if (drm == '1' || drm == 'true' || drm == 'yes') {
      return true;
    }
    return resolveKernelUnixSocketPath(processEnvironment: process) != null;
  }

  static String? resolveKernelUnixSocketPath({
    Map<String, String>? processEnvironment,
  }) {
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final uds = process[kernelUdsVariable]?.trim() ?? '';
    if (uds.isNotEmpty) {
      return uds.startsWith('unix://') ? Uri.parse(uds).path : uds;
    }
    final uiBase = process[uiBaseVariable]?.trim() ?? '';
    if (uiBase.startsWith('unix://')) {
      return Uri.parse(uiBase).path;
    }
    return null;
  }

  static String resolveSovereignRuntimeDir({
    Map<String, String>? processEnvironment,
  }) {
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final raw = process[shellRuntimeDirVariable]?.trim() ?? '';
    return raw.isNotEmpty ? raw : defaultSovereignRuntimeDir;
  }

  static String resolveSovereignConfigDir({
    Map<String, String>? processEnvironment,
  }) {
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final raw = process[shellConfigDirVariable]?.trim() ?? '';
    return raw.isNotEmpty ? raw : defaultSovereignConfigDir;
  }

  static String? cliPresenceToken;

  static String? cliShellMode;

  static String? cliWindowApp;

  static String? cliWindowKind;

  static String? cliWindowUri;

  static bool get isStandaloneConsoleWindow =>
      cliWindowKind?.trim().toLowerCase() == 'console';

  static bool get isCompanionOrbWindow =>
      cliWindowKind?.trim().toLowerCase() == 'orb';

  static void setCliArguments(List<String> args) {
    cliPresenceToken = parseCliOption(args, '--presence-token');
    cliShellMode = parseCliOption(args, '--shell-mode');
    cliWindowApp = parseCliOption(args, '--into-window-app');
    cliWindowKind = parseCliOption(args, '--into-window-kind');
    cliWindowUri = parseCliOption(args, '--into-window-uri');
  }

  static String? parsePresenceTokenArg(List<String> args) =>
      parseCliOption(args, '--presence-token');

  static String? parseCliOption(List<String> args, String flag) {
    final prefix = '$flag=';
    for (var i = 0; i < args.length; i++) {
      final arg = args[i];
      if (arg.startsWith(prefix)) {
        final value = arg.substring(prefix.length).trim();
        if (value.isNotEmpty) return value;
      } else if (arg == flag && i + 1 < args.length) {
        final value = args[i + 1].trim();
        if (value.isNotEmpty) return value;
      }
    }
    return null;
  }

  static ShellMode resolveShellMode({
    bool? isWebOverride,
    String fromDefine = const String.fromEnvironment(shellVariable),
    Map<String, String>? processEnvironment,
  }) {
    final cli = cliShellMode?.trim().toLowerCase() ?? '';
    if (cli == 'sovereign' || cli == 'sovereign-desktop') {
      return ShellMode.sovereignBareMetal;
    }
    if (cli == 'host' || cli == 'host-native') {
      return ShellMode.hostOs;
    }
    if (isWebOverride ?? kIsWeb) {
      return ShellMode.hostOs;
    }
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    if (isSovereignBareMetal(processEnvironment: process)) {
      return ShellMode.sovereignBareMetal;
    }
    final envShell =
        (fromDefine.isNotEmpty ? fromDefine : (process[shellVariable] ?? ''))
            .trim()
            .toLowerCase();
    if (envShell == 'sovereign' || envShell == 'sovereign-desktop') {
      return ShellMode.sovereignBareMetal;
    }
    return ShellMode.hostOs;
  }

  static String? resolvePresenceToken({
    String fromDefine = const String.fromEnvironment(presenceTokenVariable),
    String fromAltDefine = const String.fromEnvironment('presence-token'),
    Map<String, String>? processEnvironment,
  }) {
    final cli = cliPresenceToken;
    if (cli != null && cli.isNotEmpty) {
      return cli;
    }
    if (fromDefine.isNotEmpty) {
      return fromDefine;
    }
    if (fromAltDefine.isNotEmpty) {
      return fromAltDefine;
    }
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final raw = process[presenceTokenVariable]?.trim() ?? '';
    return raw.isEmpty ? null : raw;
  }

  static String? consumeWebPresenceToken() => surface.consumeWebPresenceToken();

  static Map<String, String> servedConfig = const {};

  static Future<void> loadServedConfig({http.Client? client}) async {
    await surface.hydrateStoredUiBase();
    if (const String.fromEnvironment(uiBaseVariable).isNotEmpty) {
      return;
    }
    servedConfig = await served.fetchServedConfig(client) ?? const {};
  }

  static bool hasConfiguredUiBase({
    String fromDefine = const String.fromEnvironment(uiBaseVariable),
    Map<String, String>? processEnvironment,
  }) {
    final raw = resolveUiBaseRaw(
      fromDefine: fromDefine,
      processEnvironment: processEnvironment,
    );
    return raw.isNotEmpty || surface.sameOriginUiBase() != null;
  }

  static void rememberUiBase(String value) => surface.storeUiBase(value);

  static void forgetUiBase() => surface.clearStoredUiBase();

  static String resolveUiBaseRaw({
    String fromDefine = const String.fromEnvironment(uiBaseVariable),
    Map<String, String>? processEnvironment,
  }) {
    if (fromDefine.isNotEmpty) {
      return fromDefine;
    }
    final fromPage = rememberedUiBase(
      query: surface.queryUiBase(),
      stored: surface.storedUiBase(),
      remember: surface.storeUiBase,
    );
    if (fromPage != null) {
      return fromPage;
    }
    final servedValue = servedConfig[uiBaseVariable] ?? '';
    if (servedValue.isNotEmpty) {
      return servedValue;
    }
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final explicit = process[uiBaseVariable] ?? '';
    if (explicit.isNotEmpty) {
      return explicit;
    }
    final udsPath = resolveKernelUnixSocketPath(processEnvironment: process);
    if (udsPath != null && udsPath.isNotEmpty) {
      return Uri(scheme: 'unix', path: udsPath).toString();
    }
    return '';
  }

  static Uri requireUiBaseUri({
    String fromDefine = const String.fromEnvironment(uiBaseVariable),
    Map<String, String>? processEnvironment,
  }) {
    final raw = resolveUiBaseRaw(
      fromDefine: fromDefine,
      processEnvironment: processEnvironment,
    );
    if (raw.isNotEmpty) {
      final parsed = Uri.parse(raw);
      if (parsed.scheme == 'unix') {
        return parsed;
      }
      return browserKernelUri(parsed, surface.sameOriginUiBase());
    }

    final sameOrigin = surface.sameOriginUiBase();
    if (sameOrigin != null) {
      return sameOrigin;
    }

    throw StateError(
      '$uiBaseVariable is required (AppHost WithFlutterHost injects it).',
    );
  }

  static String? rememberedUiBase({
    required String? query,
    required String? stored,
    required void Function(String value) remember,
  }) {
    if (query != null && query.isNotEmpty) {
      if (query != stored) {
        remember(query);
      }
      return query;
    }
    return stored == null || stored.isEmpty ? null : stored;
  }

  static String resolveShell({
    String fromDefine = const String.fromEnvironment(shellVariable),
    Map<String, String>? processEnvironment,
  }) {
    if (fromDefine.isNotEmpty) {
      return fromDefine;
    }
    final servedValue = servedConfig[shellVariable] ?? '';
    if (servedValue.isNotEmpty) {
      return servedValue;
    }
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final raw = process[shellVariable] ?? '';
    if (raw.isEmpty) {
      return defaultShellName;
    }
    return raw;
  }

  static String resolveChat({
    String fromDefine = const String.fromEnvironment(chatVariable),
    Map<String, String>? processEnvironment,
  }) {
    if (fromDefine.isNotEmpty) {
      return fromDefine;
    }
    final servedValue = servedConfig[chatVariable] ?? '';
    if (servedValue.isNotEmpty) {
      return servedValue;
    }
    final process = processEnvironment ?? process_env.readProcessEnvironment();
    final raw = process[chatVariable] ?? '';
    if (raw.isEmpty) {
      return defaultChatName;
    }
    return raw;
  }
}

Uri browserKernelUri(Uri kernel, Uri? page) {
  const loopback = {'localhost', '127.0.0.1', '::1', '[::1]'};
  if (page != null &&
      loopback.contains(kernel.host) &&
      loopback.contains(page.host)) {
    return kernel.replace(host: page.host);
  }
  return kernel;
}
