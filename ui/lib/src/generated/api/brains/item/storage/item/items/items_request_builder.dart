// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/with_rest_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\storage\{storage}\items
class ItemsRequestBuilder extends BaseRequestBuilder<ItemsRequestBuilder> {
  /// Gets an item from the ApiSdk.brains.item.storage.item.items.item collection
  ///  [rest] Unique identifier of the item
  WithRestItemRequestBuilder byRest(String rest) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('rest', () => rest);
    return WithRestItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  ItemsRequestBuilder clone() {
    return ItemsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ItemsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ItemsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/storage/{storage}/items",
        pathParameters,
      );

  /// Instantiates a new [ItemsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ItemsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/storage/{storage}/items",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
