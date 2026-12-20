part of 'neuron_channel_io.dart';

final class _GrpcWebFrameParser {
  static const int _frameData = 0x00;
  static const int _frameDataCompressed = 0x01;
  static const int _frameTrailers = 0x80;

  final BytesBuilder _buffer = BytesBuilder(copy: false);

  List<GrpcMessage> addChunk(List<int> chunk) {
    if (chunk.isEmpty) return const [];
    _buffer.add(chunk);
    final bytes = _buffer.toBytes();
    var offset = 0;
    final out = <GrpcMessage>[];

    while (bytes.length - offset >= 5) {
      final frameType = bytes[offset];
      final length = ByteData.sublistView(
        bytes,
        offset + 1,
        offset + 5,
      ).getUint32(0, Endian.big);
      if (bytes.length - offset < 5 + length) {
        break;
      }

      final payload = Uint8List.sublistView(
        bytes,
        offset + 5,
        offset + 5 + length,
      );
      offset += 5 + length;

      if (frameType == _frameData) {
        out.add(GrpcData(payload, isCompressed: false));
      } else if (frameType == _frameDataCompressed) {
        out.add(GrpcData(gzip.decode(payload), isCompressed: false));
      } else if ((frameType & _frameTrailers) != 0) {
        final raw = utf8.decode(payload, allowMalformed: true);
        out.add(GrpcMetadata(_parseTrailers(raw)));
      } else {
        throw GrpcError.unimplemented(
          'Unsupported gRPC-Web frame type: 0x${frameType.toRadixString(16)}',
        );
      }
    }

    _buffer.clear();
    if (offset < bytes.length) {
      _buffer.add(Uint8List.sublistView(bytes, offset));
    }
    return out;
  }

  static Map<String, String> _parseTrailers(String raw) {
    final headers = <String, String>{};
    for (final line in raw.split(RegExp(r'\r?\n'))) {
      if (line.isEmpty) continue;
      final colon = line.indexOf(':');
      if (colon <= 0) continue;
      final key = line.substring(0, colon).trim().toLowerCase();
      final value = line.substring(colon + 1).trim();
      if (key.isNotEmpty) {
        headers[key] = value;
      }
    }
    return headers;
  }
}
