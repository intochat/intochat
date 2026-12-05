// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/with_collection_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \{handle}
class WithHandleItemRequestBuilder
    extends BaseRequestBuilder<WithHandleItemRequestBuilder> {
  /// Gets an item from the ApiSdk.item.item collection
  ///  [collection] Unique identifier of the item
  WithCollectionItemRequestBuilder byCollection(String collection) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('collection', () => collection);
    return WithCollectionItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithHandleItemRequestBuilder clone() {
    return WithHandleItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithHandleItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithHandleItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/{handle}", pathParameters);

  /// Instantiates a new [WithHandleItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithHandleItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/{handle}", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
