// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './connect/connect_request_builder.dart';
import './disconnect/disconnect_request_builder.dart';
import './unavailable/unavailable_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\browsers
class BrowsersRequestBuilder
    extends BaseRequestBuilder<BrowsersRequestBuilder> {
  ///  The connect property
  ConnectRequestBuilder get connect {
    return ConnectRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The disconnect property
  DisconnectRequestBuilder get disconnect {
    return DisconnectRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The unavailable property
  UnavailableRequestBuilder get unavailable {
    return UnavailableRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  BrowsersRequestBuilder clone() {
    return BrowsersRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [BrowsersRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  BrowsersRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/browsers",
        pathParameters,
      );

  /// Instantiates a new [BrowsersRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  BrowsersRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/browsers", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
