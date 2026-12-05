// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './projection/projection_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\desktop
class DesktopRequestBuilder extends BaseRequestBuilder<DesktopRequestBuilder> {
  ///  The projection property
  ProjectionRequestBuilder get projection {
    return ProjectionRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  DesktopRequestBuilder clone() {
    return DesktopRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [DesktopRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  DesktopRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/desktop",
        pathParameters,
      );

  /// Instantiates a new [DesktopRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  DesktopRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/apps/desktop", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
