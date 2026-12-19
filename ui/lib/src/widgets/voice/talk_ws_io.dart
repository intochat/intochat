import 'dart:io';

import 'package:web_socket_channel/io.dart';
import 'package:web_socket_channel/web_socket_channel.dart';

import '../../core/host_environment.dart';

Future<WebSocketChannel> connectTalkWebSocket(
  Uri uri, {
  Map<String, String> headers = const {},
  String? unixSocketPath,
}) async {
  final effectiveSocketPath =
      (unixSocketPath != null && unixSocketPath.isNotEmpty)
      ? unixSocketPath
      : IntoChatOSHostEnv.resolveKernelUnixSocketPath();
  HttpClient? customClient;
  if (effectiveSocketPath != null && effectiveSocketPath.isNotEmpty) {
    final ioHttp = HttpClient();
    final unixAddress = InternetAddress(
      effectiveSocketPath,
      type: InternetAddressType.unix,
    );
    ioHttp.connectionFactory = (Uri _, String? _, int? _) =>
        Socket.startConnect(unixAddress, 0);
    customClient = ioHttp;
  }
  final channel = IOWebSocketChannel.connect(
    uri,
    headers: headers.isEmpty ? null : headers,
    customClient: customClient,
  );
  await channel.ready;
  return channel;
}
