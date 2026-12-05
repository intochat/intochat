// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './events/events_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\studios\{studioId}
class WithStudioItemRequestBuilder
    extends BaseRequestBuilder<WithStudioItemRequestBuilder> {
  ///  The events property
  EventsRequestBuilder get events {
    return EventsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithStudioItemRequestBuilder clone() {
    return WithStudioItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithStudioItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithStudioItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/studios/{studioId}",
        pathParameters,
      );

  /// Instantiates a new [WithStudioItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithStudioItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/studios/{studioId}",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
