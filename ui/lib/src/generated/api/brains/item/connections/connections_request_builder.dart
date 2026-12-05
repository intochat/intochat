// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/connection_item_request_builder.dart';
import './requests/requests_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\connections
class ConnectionsRequestBuilder
    extends BaseRequestBuilder<ConnectionsRequestBuilder> {
  ///  The requests property
  RequestsRequestBuilder get requests {
    return RequestsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Gets an item from the ApiSdk.brains.item.connections.item collection
  ///  [connectionId] Unique identifier of the item
  ConnectionItemRequestBuilder byConnectionId(String connectionId) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('connection%2Did', () => connectionId);
    return ConnectionItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  ConnectionsRequestBuilder clone() {
    return ConnectionsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ConnectionsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ConnectionsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/connections",
        pathParameters,
      );

  /// Instantiates a new [ConnectionsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ConnectionsRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/connections", {
        RequestInformation.rawUrlKey: rawUrl,
      });

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toGetRequestInformation([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.get,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<DefaultQueryParameters>(
      requestConfiguration,
      () => DefaultQueryParameters(),
    );
    return requestInfo;
  }
}
