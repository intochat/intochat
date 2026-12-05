// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../../../../models/request_body.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\{name}\request
class RequestRequestBuilder extends BaseRequestBuilder<RequestRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  RequestRequestBuilder clone() {
    return RequestRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [RequestRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  RequestRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}/request",
        pathParameters,
      );

  /// Instantiates a new [RequestRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  RequestRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}/request",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync(
    RequestBody body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation(
    RequestBody body, [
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
