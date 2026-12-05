// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './indexHtml/index_html_request_builder.dart';
import './install/install_request_builder.dart';
import './item/with_asset_path_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \artcraft\{appId}
class WithAppItemRequestBuilder
    extends BaseRequestBuilder<WithAppItemRequestBuilder> {
  ///  The indexHtml property
  IndexHtmlRequestBuilder get indexHtml {
    return IndexHtmlRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The install property
  InstallRequestBuilder get install {
    return InstallRequestBuilder(pathParameters, requestAdapter);
  }

  /// Gets an item from the ApiSdk.artcraft.item.item collection
  ///  [assetPath] Unique identifier of the item
  WithAssetPathItemRequestBuilder byAssetPath(String assetPath) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('assetPath', () => assetPath);
    return WithAssetPathItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithAppItemRequestBuilder clone() {
    return WithAppItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithAppItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithAppItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/artcraft/{appId}", pathParameters);

  /// Instantiates a new [WithAppItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithAppItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/artcraft/{appId}", {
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
