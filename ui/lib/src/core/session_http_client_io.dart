import 'dart:io';

import 'package:http/http.dart' as http;
import 'package:http/io_client.dart';

import 'host_environment.dart';

/// Creates a `dart:io` HTTP client for Kernel REST, SSE journal tail, and multipart
/// calls. When `baseUri` uses `unix:///run/intochat/neurons.sock` (or
/// `INTOCHAT_KERNEL_UDS` is configured), binds `HttpClient.connectionFactory`
/// directly to `InternetAddressType.unix` with zero TCP sockets (#930).
http.Client createSessionHttpClient({Uri? baseUri}) {
  final socketPath = (baseUri != null && baseUri.scheme == 'unix')
      ? Uri.decodeComponent(baseUri.path)
      : IntoChatOSHostEnv.resolveKernelUnixSocketPath();
  if (socketPath != null && socketPath.isNotEmpty) {
    final ioHttp = HttpClient();
    final unixAddress = InternetAddress(
      socketPath,
      type: InternetAddressType.unix,
    );
    ioHttp.connectionFactory = (Uri uri, String? proxyHost, int? proxyPort) =>
        Socket.startConnect(unixAddress, 0);
    return IOClient(ioHttp);
  }
  return http.Client();
}
