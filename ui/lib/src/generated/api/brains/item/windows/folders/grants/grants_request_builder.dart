// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../../../../models/windows_folder_grant_input.dart';
import './item/with_app_key_item_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\windows\folders\grants
class GrantsRequestBuilder extends BaseRequestBuilder<GrantsRequestBuilder> {
  /// Gets an item from the ApiSdk.brains.item.windows.folders.grants.item collection
  ///  [appKey] Unique identifier of the item
  WithAppKeyItemRequestBuilder byAppKey(String appKey) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('appKey', () => appKey);
    return WithAppKeyItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  GrantsRequestBuilder clone() {
    return GrantsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [GrantsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  GrantsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/folders/grants",
        pathParameters,
      );

  /// Instantiates a new [GrantsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  GrantsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/folders/grants",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync(
    WindowsFolderGrantInput body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation(
    WindowsFolderGrantInput body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.post,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<DefaultQueryParameters>(
      requestConfiguration,
      () => DefaultQueryParameters(),
    );
    requestInfo.setContentFromParsable(
      requestAdapter,
      'application/json',
      body,
    );
    return requestInfo;
  }
}
