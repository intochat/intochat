import 'package:web_socket_channel/web_socket_channel.dart';

WebSocketChannel connectTalkWebSocket(
  Uri uri, {
  Map<String, String> headers = const {},
}) => WebSocketChannel.connect(uri);
