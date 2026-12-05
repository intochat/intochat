// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import '../../../../../models/settings_request.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\{name}\settings
class SettingsRequestBuilder
    extends BaseRequestBuilder<SettingsRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  SettingsRequestBuilder clone() {
    return SettingsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [SettingsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  SettingsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}/settings",
        pathParameters,
      );

  /// Instantiates a new [SettingsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  SettingsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}/settings",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> putAsync(
    SettingsRequest body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPutRequestInformation(body, requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [body] The request body
  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPutRequestInformation(
    SettingsRequest body, [
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.put,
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
