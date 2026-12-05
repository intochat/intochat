// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './capabilities_request_builder_get_query_parameters.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\integrations\capabilities
class CapabilitiesRequestBuilder
    extends BaseRequestBuilder<CapabilitiesRequestBuilder> {
  /// Clones the requestbuilder.
  @override
  CapabilitiesRequestBuilder clone() {
    return CapabilitiesRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [CapabilitiesRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  CapabilitiesRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/integrations/capabilities{?kind*}",
        pathParameters,
      );

  /// Instantiates a new [CapabilitiesRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  CapabilitiesRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/integrations/capabilities{?kind*}",
        {RequestInformation.rawUrlKey: rawUrl},
      );

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(
      RequestConfiguration<CapabilitiesRequestBuilderGetQueryParameters>,
    )?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toGetRequestInformation([
    void Function(
      RequestConfiguration<CapabilitiesRequestBuilderGetQueryParameters>,
    )?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.get,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<CapabilitiesRequestBuilderGetQueryParameters>(
      requestConfiguration,
      () => CapabilitiesRequestBuilderGetQueryParameters(),
    );
    return requestInfo;
  }
}
