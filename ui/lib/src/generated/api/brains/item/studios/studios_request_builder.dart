// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './item/with_studio_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\studios
class StudiosRequestBuilder extends BaseRequestBuilder<StudiosRequestBuilder> {
  /// Gets an item from the ApiSdk.brains.item.studios.item collection
  ///  [studioId] Unique identifier of the item
  WithStudioItemRequestBuilder byStudioId(String studioId) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('studioId', () => studioId);
    return WithStudioItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  StudiosRequestBuilder clone() {
    return StudiosRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [StudiosRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  StudiosRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/studios",
        pathParameters,
      );

  /// Instantiates a new [StudiosRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  StudiosRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/studios", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
