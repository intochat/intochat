// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/with_path_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\{name}\children
class ChildrenRequestBuilder
    extends BaseRequestBuilder<ChildrenRequestBuilder> {
  /// Gets an item from the ApiSdk.brains.item.apps.item.children.item collection
  ///  [path] Unique identifier of the item
  WithPathItemRequestBuilder byPath(String path) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('path', () => path);
    return WithPathItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  ChildrenRequestBuilder clone() {
    return ChildrenRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ChildrenRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ChildrenRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}/children",
        pathParameters,
      );

  /// Instantiates a new [ChildrenRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ChildrenRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}/children",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
