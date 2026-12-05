// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './invoke/invoke_request_builder.dart';
import './logs/logs_request_builder.dart';
import './signals/signals_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \edge\sandbox
class SandboxRequestBuilder extends BaseRequestBuilder<SandboxRequestBuilder> {
    ///  The invoke property
    InvokeRequestBuilder get invoke {
        return InvokeRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The logs property
    LogsRequestBuilder get logs {
        return LogsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The signals property
    SignalsRequestBuilder get signals {
        return SignalsRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    SandboxRequestBuilder clone() {
        return SandboxRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [SandboxRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    SandboxRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/edge/sandbox", pathParameters) ;
    /// Instantiates a new [SandboxRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    SandboxRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/edge/sandbox", {RequestInformation.rawUrlKey : rawUrl}) ;
}
