// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\devices\enrollment\live
class LiveRequestBuilder extends BaseRequestBuilder<LiveRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  LiveRequestBuilder clone() {
    return LiveRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [LiveRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  LiveRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/devices/enrollment/live",
        pathParameters,
      );

  /// Instantiates a new [LiveRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  LiveRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/devices/enrollment/live",
        {RequestInformation.rawUrlKey: rawUrl},
      );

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
