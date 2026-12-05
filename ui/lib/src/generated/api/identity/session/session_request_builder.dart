// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './brain/brain_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \identity\session
class SessionRequestBuilder extends BaseRequestBuilder<SessionRequestBuilder> {
  ///  The brain property
  BrainRequestBuilder get brain {
    return BrainRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  SessionRequestBuilder clone() {
    return SessionRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [SessionRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  SessionRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/identity/session", pathParameters);

  /// Instantiates a new [SessionRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  SessionRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/identity/session", {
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
