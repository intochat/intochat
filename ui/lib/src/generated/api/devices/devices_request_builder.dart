// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './enrollment/enrollment_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \devices
class DevicesRequestBuilder extends BaseRequestBuilder<DevicesRequestBuilder> {
    ///  The enrollment property
    EnrollmentRequestBuilder get enrollment {
        return EnrollmentRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    DevicesRequestBuilder clone() {
        return DevicesRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [DevicesRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    DevicesRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/devices", pathParameters) ;
    /// Instantiates a new [DevicesRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    DevicesRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/devices", {RequestInformation.rawUrlKey : rawUrl}) ;
}
