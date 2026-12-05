// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../models/claim_brain_request.dart';

/// auto generated
/// Builds and executes requests for operations under \identity\claim
class ClaimRequestBuilder extends BaseRequestBuilder<ClaimRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  ClaimRequestBuilder clone() {
    return ClaimRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [ClaimRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ClaimRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/identity/claim", pathParameters);

  /// Instantiates a new [ClaimRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  ClaimRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/identity/claim", {
        RequestInformation.rawUrlKey: rawUrl,
      });

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync(
    ClaimBrainRequest body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation(
    ClaimBrainRequest body, [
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
