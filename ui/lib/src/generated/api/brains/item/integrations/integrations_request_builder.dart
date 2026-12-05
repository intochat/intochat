// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './capabilities/capabilities_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\integrations
class IntegrationsRequestBuilder
    extends BaseRequestBuilder<IntegrationsRequestBuilder> {
  ///  The capabilities property
  CapabilitiesRequestBuilder get capabilities {
    return CapabilitiesRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  IntegrationsRequestBuilder clone() {
    return IntegrationsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [IntegrationsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  IntegrationsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/integrations",
        pathParameters,
      );

  /// Instantiates a new [IntegrationsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  IntegrationsRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/integrations", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
