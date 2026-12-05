// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './read/read_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\notifications\{id}
class NotificationsItemRequestBuilder
    extends BaseRequestBuilder<NotificationsItemRequestBuilder> {
  ///  The read property
  ReadRequestBuilder get read {
    return ReadRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  NotificationsItemRequestBuilder clone() {
    return NotificationsItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [NotificationsItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  NotificationsItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/notifications/{id}",
        pathParameters,
      );

  /// Instantiates a new [NotificationsItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  NotificationsItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/notifications/{id}",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
