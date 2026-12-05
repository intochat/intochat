// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './gmail/gmail_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \google
class GoogleRequestBuilder extends BaseRequestBuilder<GoogleRequestBuilder> {
    ///  The gmail property
    GmailRequestBuilder get gmail {
        return GmailRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    GoogleRequestBuilder clone() {
        return GoogleRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [GoogleRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    GoogleRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/google", pathParameters) ;
    /// Instantiates a new [GoogleRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    GoogleRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/google", {RequestInformation.rawUrlKey : rawUrl}) ;
}
