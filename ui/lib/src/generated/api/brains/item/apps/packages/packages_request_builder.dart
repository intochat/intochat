// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './compile/compile_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\packages
class PackagesRequestBuilder
    extends BaseRequestBuilder<PackagesRequestBuilder> {
  ///  The compile property
  CompileRequestBuilder get compile {
    return CompileRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  PackagesRequestBuilder clone() {
    return PackagesRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [PackagesRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  PackagesRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/packages",
        pathParameters,
      );

  /// Instantiates a new [PackagesRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  PackagesRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/apps/packages", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
