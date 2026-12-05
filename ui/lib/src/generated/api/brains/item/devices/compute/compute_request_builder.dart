// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './nodes/nodes_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\devices\compute
class ComputeRequestBuilder extends BaseRequestBuilder<ComputeRequestBuilder> {
  ///  The nodes property
  NodesRequestBuilder get nodes {
    return NodesRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  ComputeRequestBuilder clone() {
    return ComputeRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ComputeRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ComputeRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/devices/compute",
        pathParameters,
      );

  /// Instantiates a new [ComputeRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ComputeRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/devices/compute", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
