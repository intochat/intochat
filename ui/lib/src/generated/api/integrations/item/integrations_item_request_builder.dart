// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './registration/registration_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \integrations\{id}
class IntegrationsItemRequestBuilder
    extends BaseRequestBuilder<IntegrationsItemRequestBuilder> {
  ///  The registration property
  RegistrationRequestBuilder get registration {
    return RegistrationRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  IntegrationsItemRequestBuilder clone() {
    return IntegrationsItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [IntegrationsItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  IntegrationsItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/integrations/{id}", pathParameters);

  /// Instantiates a new [IntegrationsItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  IntegrationsItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/integrations/{id}", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
