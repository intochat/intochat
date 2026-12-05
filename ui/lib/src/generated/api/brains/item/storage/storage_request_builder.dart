// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/with_storage_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\storage
class StorageRequestBuilder extends BaseRequestBuilder<StorageRequestBuilder> {
  /// Gets an item from the ApiSdk.brains.item.storage.item collection
  ///  [storage] Unique identifier of the item
  WithStorageItemRequestBuilder byStorage(String storage) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('storage', () => storage);
    return WithStorageItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  StorageRequestBuilder clone() {
    return StorageRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [StorageRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  StorageRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/storage",
        pathParameters,
      );

  /// Instantiates a new [StorageRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  StorageRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/storage", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
