// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './sandbox/sandbox_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \edge
class EdgeRequestBuilder extends BaseRequestBuilder<EdgeRequestBuilder> {
    ///  The sandbox property
    SandboxRequestBuilder get sandbox {
        return SandboxRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    EdgeRequestBuilder clone() {
        return EdgeRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [EdgeRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    EdgeRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/edge", pathParameters) ;
    /// Instantiates a new [EdgeRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    EdgeRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/edge", {RequestInformation.rawUrlKey : rawUrl}) ;
}
