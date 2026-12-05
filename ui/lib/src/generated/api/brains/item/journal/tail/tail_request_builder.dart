// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './tail_request_builder_get_query_parameters.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\journal\tail
class TailRequestBuilder extends BaseRequestBuilder<TailRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  TailRequestBuilder clone() {
    return TailRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [TailRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  TailRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/journal/tail{?since*}",
        pathParameters,
      );

  /// Instantiates a new [TailRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  TailRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/journal/tail{?since*}",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(RequestConfiguration<TailRequestBuilderGetQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toGetRequestInformation([
    void Function(RequestConfiguration<TailRequestBuilderGetQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.get,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<TailRequestBuilderGetQueryParameters>(
      requestConfiguration,
      () => TailRequestBuilderGetQueryParameters(),
    );
    return requestInfo;
  }
}
