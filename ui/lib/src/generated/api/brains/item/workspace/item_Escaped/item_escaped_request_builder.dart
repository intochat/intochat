// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item_escaped_request_builder_get_query_parameters.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\workspace\item
class ItemEscapedRequestBuilder
    extends BaseRequestBuilder<ItemEscapedRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  ItemEscapedRequestBuilder clone() {
    return ItemEscapedRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ItemEscapedRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ItemEscapedRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/workspace/item{?path*}",
        pathParameters,
      );

  /// Instantiates a new [ItemEscapedRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ItemEscapedRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/workspace/item{?path*}",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(
      RequestConfiguration<ItemEscapedRequestBuilderGetQueryParameters>,
    )?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toGetRequestInformation([
    void Function(
      RequestConfiguration<ItemEscapedRequestBuilderGetQueryParameters>,
    )?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.get,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<ItemEscapedRequestBuilderGetQueryParameters>(
      requestConfiguration,
      () => ItemEscapedRequestBuilderGetQueryParameters(),
    );
    return requestInfo;
  }
}
