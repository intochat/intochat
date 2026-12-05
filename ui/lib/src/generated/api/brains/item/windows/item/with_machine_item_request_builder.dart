// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './roots/roots_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\windows\{machineId}
class WithMachineItemRequestBuilder
    extends BaseRequestBuilder<WithMachineItemRequestBuilder> {
  ///  The roots property
  RootsRequestBuilder get roots {
    return RootsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithMachineItemRequestBuilder clone() {
    return WithMachineItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithMachineItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithMachineItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/{machineId}",
        pathParameters,
      );

  /// Instantiates a new [WithMachineItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithMachineItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/windows/{machineId}",
        {RequestInformation.rawUrlKey: rawUrl},
      );
}
