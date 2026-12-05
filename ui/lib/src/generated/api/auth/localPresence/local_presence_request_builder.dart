// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../models/local_presence_request.dart';

/// auto generated
/// Builds and executes requests for operations under \auth\local-presence
class LocalPresenceRequestBuilder
    extends BaseRequestBuilder<LocalPresenceRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  LocalPresenceRequestBuilder clone() {
    return LocalPresenceRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [LocalPresenceRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  LocalPresenceRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/auth/local-presence", pathParameters);

  /// Instantiates a new [LocalPresenceRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  LocalPresenceRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/auth/local-presence", {
        RequestInformation.rawUrlKey: rawUrl,
      });

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync(
    LocalPresenceRequest body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation(
    LocalPresenceRequest body, [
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
