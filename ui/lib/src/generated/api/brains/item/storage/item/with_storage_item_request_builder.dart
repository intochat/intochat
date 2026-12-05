// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './items/items_request_builder.dart';
import './overwrites/overwrites_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\storage\{storage}
class WithStorageItemRequestBuilder
    extends BaseRequestBuilder<WithStorageItemRequestBuilder> {
  ///  The items property
  ItemsRequestBuilder get items {
    return ItemsRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The overwrites property
  OverwritesRequestBuilder get overwrites {
    return OverwritesRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithStorageItemRequestBuilder clone() {
    return WithStorageItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithStorageItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithStorageItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/storage/{storage}",
        pathParameters,
      );

  /// Instantiates a new [WithStorageItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithStorageItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/storage/{storage}",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
