// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './ino/ino_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \agui
class AguiRequestBuilder extends BaseRequestBuilder<AguiRequestBuilder> {
    ///  The ino property
    InoRequestBuilder get ino {
        return InoRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    AguiRequestBuilder clone() {
        return AguiRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [AguiRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    AguiRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/agui", pathParameters) ;
    /// Instantiates a new [AguiRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    AguiRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/agui", {RequestInformation.rawUrlKey : rawUrl}) ;
}
