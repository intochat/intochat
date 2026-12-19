import 'dart:io';

import 'package:http/http.dart' as http;
import 'package:http/io_client.dart';

import 'host_environment.dart';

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
