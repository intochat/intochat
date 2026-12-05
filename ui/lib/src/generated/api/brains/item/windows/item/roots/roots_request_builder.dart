// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './allow/allow_request_builder.dart';
import './revoke/revoke_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\windows\{machineId}\roots
class RootsRequestBuilder extends BaseRequestBuilder<RootsRequestBuilder> {
  ///  The allow property
  AllowRequestBuilder get allow {
    return AllowRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The revoke property
  RevokeRequestBuilder get revoke {
    return RevokeRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  RootsRequestBuilder clone() {
    return RootsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [RootsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  RootsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/{machineId}/roots",
        pathParameters,
      );

  /// Instantiates a new [RootsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  RootsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/{machineId}/roots",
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
