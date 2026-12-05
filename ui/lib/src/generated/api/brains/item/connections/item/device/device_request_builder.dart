// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './poll/poll_request_builder.dart';
import './start/start_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\connections\{connection-id}\device
class DeviceRequestBuilder extends BaseRequestBuilder<DeviceRequestBuilder> {
  ///  The poll property
  PollRequestBuilder get poll {
    return PollRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The start property
  StartRequestBuilder get start {
    return StartRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  DeviceRequestBuilder clone() {
    return DeviceRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [DeviceRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  DeviceRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections/{connection%2Did}/device",
        pathParameters,
      );

  /// Instantiates a new [DeviceRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  DeviceRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections/{connection%2Did}/device",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
