// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './disconnect/disconnect_request_builder.dart';
import './probe/probe_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\connections\{connection-id}\{connectionId}
class WithConnectionItemRequestBuilder
    extends BaseRequestBuilder<WithConnectionItemRequestBuilder> {
  ///  The disconnect property
  DisconnectRequestBuilder get disconnect {
    return DisconnectRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The probe property
  ProbeRequestBuilder get probe {
    return ProbeRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithConnectionItemRequestBuilder clone() {
    return WithConnectionItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithConnectionItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithConnectionItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections/{connection%2Did}/{connectionId}",
        pathParameters,
      );

  /// Instantiates a new [WithConnectionItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithConnectionItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections/{connection%2Did}/{connectionId}",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
