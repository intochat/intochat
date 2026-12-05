// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
/// Builds and executes requests for operations under \devices\enrollment\redeem
class RedeemRequestBuilder extends BaseRequestBuilder<RedeemRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  RedeemRequestBuilder clone() {
    return RedeemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [RedeemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  RedeemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/devices/enrollment/redeem",
        pathParameters,
      );

  /// Instantiates a new [RedeemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  RedeemRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/devices/enrollment/redeem", {
        RequestInformation.rawUrlKey: rawUrl,
      });

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> postAsync([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toPostRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toPostRequestInformation([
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
    return requestInfo;
  }
}
