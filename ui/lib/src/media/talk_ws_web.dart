import 'package:web_socket_channel/web_socket_channel.dart';

Future<WebSocketChannel> connectTalkWebSocket(
  Uri uri, {
  Map<String, String> headers = const {},
  String? unixSocketPath,
}) async {
  final channel = WebSocketChannel.connect(uri);
  await channel.ready;
  return channel;
}
