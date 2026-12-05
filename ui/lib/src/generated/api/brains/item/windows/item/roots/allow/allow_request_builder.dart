// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../../../../../models/windows_root_input.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\windows\{machineId}\roots\allow
class AllowRequestBuilder extends BaseRequestBuilder<AllowRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  AllowRequestBuilder clone() {
    return AllowRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [AllowRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  AllowRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/{machineId}/roots/allow",
        pathParameters,
      );

  /// Instantiates a new [AllowRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  AllowRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/{machineId}/roots/allow",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync(
    WindowsRootInput body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation(
    WindowsRootInput body, [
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
