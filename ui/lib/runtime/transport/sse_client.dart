import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:http/http.dart' as http;

@immutable
final class SseEvent {
  const SseEvent({required this.event, required this.data, this.id});

  final String event;
  final String data;
  final String? id;
}

/// Pure-Dart Server-Sent Events (SSE) client with `Last-Event-ID` resume and
/// bounded exponential reconnect backoff.
final class SseClient {
  SseClient(this._http);

  final http.Client _http;

  Stream<SseEvent> connect(
    Uri uri, {
    Map<String, String> Function()? headers,
    void Function(bool connected)? onConnectionChanged,
    Duration initialBackoff = const Duration(milliseconds: 500),
    Duration maxBackoff = const Duration(seconds: 5),
  }) {
    late final StreamController<SseEvent> controller;
    var cancelled = false;
    var connected = false;

    void setConnected(bool value) {
      if (connected == value) return;
      connected = value;
      onConnectionChanged?.call(value);
    }

    Future<void> run() async {
      String? lastEventId;
      var backoff = initialBackoff;

      while (!cancelled) {
        try {
          final req = http.Request('GET', uri);
          req.headers['accept'] = 'text/event-stream';
          req.headers['cache-control'] = 'no-cache';
          if (headers != null) {
            req.headers.addAll(headers());
          }
          if (lastEventId != null && lastEventId.isNotEmpty) {
            req.headers['last-event-id'] = lastEventId;
          }

          final response = await _http.send(req);
          if (response.statusCode < 200 || response.statusCode >= 300) {
            await response.stream.drain<void>();
            throw StateError('SSE $uri returned HTTP ${response.statusCode}');
          }
          if (cancelled) {
            await response.stream.drain<void>();
            break;
          }

          backoff = initialBackoff;
          setConnected(true);
          var eventType = 'message';
          String? eventId;
          final dataLines = <String>[];

          await for (final line
              in response.stream
                  .transform(utf8.decoder)
                  .transform(const LineSplitter())) {
            if (cancelled) break;
            if (line.isEmpty) {
              if (dataLines.isNotEmpty) {
                final payload = dataLines.join('\n');
                if (eventId != null && eventId.isNotEmpty) {
                  lastEventId = eventId;
                }
                if (!controller.isClosed) {
                  controller.add(
                    SseEvent(event: eventType, data: payload, id: eventId),
                  );
                }
              }
              eventType = 'message';
              eventId = null;
              dataLines.clear();
              continue;
            }
            if (line.startsWith(':')) continue;
            final colon = line.indexOf(':');
            final field = colon < 0 ? line : line.substring(0, colon);
            var value = colon < 0 ? '' : line.substring(colon + 1);
            if (value.startsWith(' ')) value = value.substring(1);

            switch (field) {
              case 'event':
                eventType = value;
              case 'id':
                eventId = value;
              case 'data':
                dataLines.add(value);
            }
          }
        } catch (_) {
          if (cancelled) break;
        } finally {
          setConnected(false);
        }

        if (cancelled) break;
        await Future<void>.delayed(backoff);
        final nextMs = (backoff.inMilliseconds * 2).clamp(
          initialBackoff.inMilliseconds,
          maxBackoff.inMilliseconds,
        );
        backoff = Duration(milliseconds: nextMs);
      }

      setConnected(false);
      if (!controller.isClosed) {
        await controller.close();
      }
    }

    controller = StreamController<SseEvent>(
      onListen: () => unawaited(run()),
      onCancel: () {
        cancelled = true;
        setConnected(false);
      },
    );
    return controller.stream;
  }
}
