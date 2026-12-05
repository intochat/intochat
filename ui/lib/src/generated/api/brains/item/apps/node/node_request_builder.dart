// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './node_request_builder_get_query_parameters.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\node
class NodeRequestBuilder extends BaseRequestBuilder<NodeRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  NodeRequestBuilder clone() {
    return NodeRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [NodeRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  NodeRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/node?kind={kind}&name={name}",
        pathParameters,
      );

  /// Instantiates a new [NodeRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  NodeRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/node?kind={kind}&name={name}",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(RequestConfiguration<NodeRequestBuilderGetQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toGetRequestInformation([
    void Function(RequestConfiguration<NodeRequestBuilderGetQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.get,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<NodeRequestBuilderGetQueryParameters>(
      requestConfiguration,
      () => NodeRequestBuilderGetQueryParameters(),
    );
    return requestInfo;
  }
}
