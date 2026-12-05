// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './shutdown/shutdown_request_builder.dart';
import './status/status_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \runtime
class RuntimeRequestBuilder extends BaseRequestBuilder<RuntimeRequestBuilder> {
    ///  The shutdown property
    ShutdownRequestBuilder get shutdown {
        return ShutdownRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The status property
    StatusRequestBuilder get status {
        return StatusRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    RuntimeRequestBuilder clone() {
        return RuntimeRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [RuntimeRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    RuntimeRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/runtime", pathParameters) ;
    /// Instantiates a new [RuntimeRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    RuntimeRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/runtime", {RequestInformation.rawUrlKey : rawUrl}) ;
}
