import 'dart:async';
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:grpc/grpc.dart' show GrpcError;
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  group('FriendlyErrorFormatter', () {
    test('parses RFC 7807 ProblemDetails JSON cleanly', () {
      final problemJson = jsonEncode({
        'type': 'https://tools.ietf.org/html/rfc9110#section-15.5.4',
        'title': 'Forbidden',
        'status': 403,
        'detail': 'Video calls require a saved brain.',
      });
      final error = UiRequestException(
        'POST',
        '/ai/calls/start',
        403,
        problemJson,
      );

      final result = FriendlyErrorFormatter.format(
        error,
        action: 'start the video call',
      );

      expect(
        result.summary,
        "Couldn't start the video call. Video calls require a saved brain.",
      );
      expect(result.statusCode, 403);
      expect(result.retryable, isFalse);
      expect(
        result.technicalDetails,
        contains('Video calls require a saved brain.'),
      );
    });

    test('strips raw HTTP 500 ASP.NET stack trace and HEADERS block from inline summary', () {
      final stackTrace = '''
System.UnauthorizedAccessException: Cross-brain security violation: Caller in brain 'owner' cannot invoke grain in brain 'system'.
   at DigitalBrain.Runtime.Orleans.Hosting.OrleansNeuronDispatcher.UnwrapOutcome(Nullable`1 result) in E:\\intochat\\intochat\\framework\\src\\DigitalBrain.Runtime.Orleans\\Hosting\\OrleansNeuronDispatcher.cs:line 98
   at IntoChat.OS.Modules.AI.Calls.Application.StartCallHandler.HandleAsync(Caller caller, String conversationId) in E:\\intochat\\intochat\\src\\Modules\\AI\\Calls\\Application\\StartCallHandler.cs:line 74
--- End of stack trace from previous location ---
   at Microsoft.AspNetCore.Diagnostics.DeveloperExceptionPageMiddlewareImpl.Invoke(HttpContext context)

HEADERS
=======
Host: localhost:5310
User-Agent: Dart/3.13 (dart:io)
x-intochat-presence: A-48pJSkHemtcgho26XU3z2cG22X0hWOpknOiqUMMC0
''';
      final error = UiRequestException(
        'POST',
        '/ai/calls/start',
        500,
        stackTrace,
      );

      final result = FriendlyErrorFormatter.format(
        error,
        action: 'start the video call',
      );

      expect(
        result.summary,
        "Couldn't start the video call. The server ran into an error.",
      );
      expect(
        result.summary,
        isNot(contains('System.UnauthorizedAccessException')),
      );
      expect(result.summary, isNot(contains('HEADERS')));
      expect(result.summary, isNot(contains('at DigitalBrain')));
      expect(result.statusCode, 500);
      expect(result.retryable, isTrue);
      expect(
        result.technicalDetails,
        contains('Cross-brain security violation'),
      );
    });

    test('handles raw StateError HTTP 500 from CallApi fallback path', () {
      final error = StateError(
        'POST /ai/calls/start failed: 503 Service Unavailable\n   at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http.HttpProtocol.ProcessRequests()',
      );

      final result = FriendlyErrorFormatter.format(
        error,
        action: 'start the video call',
      );

      expect(
        result.summary,
        "Couldn't start the video call. The service is temporarily unavailable.",
      );
      expect(result.statusCode, 503);
      expect(result.retryable, isTrue);
      expect(result.technicalDetails, isNotNull);
    });

    test('maps TimeoutException and network socket failures cleanly', () {
      final timeout = FriendlyErrorFormatter.format(
        TimeoutException(
          'POST /ai/calls/start timed out',
          const Duration(seconds: 20),
        ),
        action: 'start the voice call',
      );
      expect(
        timeout.summary,
        "Couldn't start the voice call. The request timed out. Try again.",
      );
      expect(timeout.retryable, isTrue);

      final network = FriendlyErrorFormatter.format(
        Exception(
          'ClientException with SocketException: Connection refused (OS Error: Connection refused)',
        ),
        action: 'start the voice call',
      );
      expect(
        network.summary,
        "Couldn't start the voice call. Check your connection and try again.",
      );
      expect(network.technicalDetails, contains('SocketException'));
    });

    test('preserves already-friendly domain messages cleanly', () {
      final result = FriendlyErrorFormatter.format(
        'LiveKit offline',
        action: 'start the voice call',
      );

      expect(result.summary, 'LiveKit offline');
      expect(result.technicalDetails, isNull);
    });

    test('formats GrpcError HTTP/2 and transport failures cleanly', () {
      const http2Error = GrpcError.unknown(
        'HTTP/2 error: Connection error: Connection is being forcefully terminated. (errorCode: 1)',
      );
      final interrupted = FriendlyErrorFormatter.format(
        http2Error,
        action: 'send your message',
      );
      expect(
        interrupted.summary,
        "Couldn't send your message. The connection was interrupted. Try again.",
      );
      expect(interrupted.retryable, isTrue);
      expect(interrupted.technicalDetails, contains('HTTP/2 error'));

      const unavailable = GrpcError.unavailable('connect failed');
      final unreachable = FriendlyErrorFormatter.format(
        unavailable,
        action: 'refresh this conversation',
      );
      expect(
        unreachable.summary,
        "Couldn't refresh this conversation. The server is unreachable. Check your connection and try again.",
      );
      expect(unreachable.retryable, isTrue);

      const deadline = GrpcError.deadlineExceeded('timed out');
      final timedOut = FriendlyErrorFormatter.format(
        deadline,
        action: 'send your message',
      );
      expect(
        timedOut.summary,
        "Couldn't send your message. The request timed out. Try again.",
      );
      expect(timedOut.retryable, isTrue);

      const unauth = GrpcError.unauthenticated('expired');
      final signedOut = FriendlyErrorFormatter.format(
        unauth,
        action: 'open this conversation',
      );
      expect(
        signedOut.summary,
        "Couldn't open this conversation. Your session expired—please sign in again.",
      );
      expect(signedOut.retryable, isFalse);
    });

    test('sanitizes Orleans timeout and neuron diagnostic errors', () {
      final orleansTimeout = FriendlyErrorFormatter.format(
        'Response did not arrive on time in 00:00:30 for message: Request S127.0.0.1:11111',
        action: 'send your message',
      );
      expect(
        orleansTimeout.summary,
        "Couldn't send your message. The request timed out. Try again.",
      );
      expect(
        orleansTimeout.summary,
        isNot(contains('Response did not arrive')),
      );
      expect(orleansTimeout.retryable, isTrue);

      final interleave = FriendlyErrorFormatter.format(
        'Method Invoke is not marked IsAlwaysInterleave on grain',
        action: 'send your message',
      );
      expect(
        interleave.summary,
        "Couldn't send your message. Something went wrong on the server.",
      );
      expect(interleave.summary, isNot(contains('IsAlwaysInterleave')));

      final neuronHost = FriendlyErrorFormatter.format(
        'Failed calling neuron.host/ai.turn-engine',
        action: 'send your message',
      );
      expect(
        neuronHost.summary,
        "Couldn't send your message. Something went wrong on the server.",
      );
      expect(neuronHost.summary, isNot(contains('neuron.host/')));
    });
  });
}
