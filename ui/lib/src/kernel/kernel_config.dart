import '../core/host_environment.dart';

final class KernelConfig {
  const KernelConfig({
    required this.baseUri,
    required this.shellMode,
    this.udsPath,
    this.presenceToken,
  });

  factory KernelConfig.fromEnvironment({
    Map<String, String>? processEnvironment,
  }) {
    return KernelConfig(
      baseUri: IntoChatOSHostEnv.requireUiBaseUri(
        processEnvironment: processEnvironment,
      ),
      shellMode: IntoChatOSHostEnv.resolveShellMode(
        processEnvironment: processEnvironment,
      ),
      udsPath: IntoChatOSHostEnv.resolveKernelUnixSocketPath(
        processEnvironment: processEnvironment,
      ),
      presenceToken: IntoChatOSHostEnv.resolvePresenceToken(
        processEnvironment: processEnvironment,
      ),
    );
  }

  final Uri baseUri;
  final ShellMode shellMode;
  final String? udsPath;
  final String? presenceToken;
}
