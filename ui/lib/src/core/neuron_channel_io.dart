import 'dart:io';

import 'package:grpc/grpc.dart';
import 'package:grpc/grpc_connection_interface.dart';

import 'grpc_web_io_channel.dart';

String _deriveH2cSocketPath(String ownerSocketPath) {
  final lastSlash = ownerSocketPath.lastIndexOf(RegExp(r'[/\\]'));
  final lastDot = ownerSocketPath.lastIndexOf('.');
  if (lastDot > lastSlash) {
    return '${ownerSocketPath.substring(0, lastDot)}.h2c${ownerSocketPath.substring(lastDot)}';
  }
  return '$ownerSocketPath.h2c';
}

ClientChannelBase createNeuronChannel(Uri baseUri) {
  if (baseUri.scheme == 'unix') {
    final socketPath = Uri.decodeComponent(baseUri.path);
    final h2cPath = _deriveH2cSocketPath(socketPath);
    final targetPath = File(h2cPath).existsSync() ? h2cPath : socketPath;
    return ClientChannel(
      InternetAddress(targetPath, type: InternetAddressType.unix),
      port: 0,
      options: const ChannelOptions(credentials: ChannelCredentials.insecure()),
    );
  }
  if (baseUri.scheme == 'http') {
    return HttpGrpcWebClientChannel(baseUri);
  }
  final isHttps = baseUri.scheme == 'https';
  return ClientChannel(
    baseUri.host,
    port: baseUri.hasPort ? baseUri.port : (isHttps ? 443 : 80),
    options: ChannelOptions(
      credentials: isHttps
          ? const ChannelCredentials.secure()
          : const ChannelCredentials.insecure(),
      idleTimeout: const Duration(minutes: 4),
      connectionTimeout: const Duration(seconds: 10),
    ),
  );
}

CallOptions platformCallOptions() => CallOptions();
