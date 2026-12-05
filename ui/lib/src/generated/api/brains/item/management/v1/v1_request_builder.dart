// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './observation/observation_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\management\v1
class V1RequestBuilder extends BaseRequestBuilder<V1RequestBuilder> {
  ///  The observation property
  ObservationRequestBuilder get observation {
    return ObservationRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  V1RequestBuilder clone() {
    return V1RequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [V1RequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  V1RequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/management/v1",
        pathParameters,
      );

  /// Instantiates a new [V1RequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  V1RequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/management/v1", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
