// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './watch/watch_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \google\gmail
class GmailRequestBuilder extends BaseRequestBuilder<GmailRequestBuilder> {
    ///  The watch property
    WatchRequestBuilder get watch {
        return WatchRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    GmailRequestBuilder clone() {
        return GmailRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [GmailRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    GmailRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/google/gmail", pathParameters) ;
    /// Instantiates a new [GmailRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    GmailRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/google/gmail", {RequestInformation.rawUrlKey : rawUrl}) ;
}
