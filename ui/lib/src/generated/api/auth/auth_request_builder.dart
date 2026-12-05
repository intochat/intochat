// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './check/check_request_builder.dart';
import './localPresence/local_presence_request_builder.dart';
import './webviewEnter/webview_enter_request_builder.dart';
import './webviewTicket/webview_ticket_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \auth
class AuthRequestBuilder extends BaseRequestBuilder<AuthRequestBuilder> {
    ///  The check property
    CheckRequestBuilder get check {
        return CheckRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The localPresence property
    LocalPresenceRequestBuilder get localPresence {
        return LocalPresenceRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The webviewEnter property
    WebviewEnterRequestBuilder get webviewEnter {
        return WebviewEnterRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The webviewTicket property
    WebviewTicketRequestBuilder get webviewTicket {
        return WebviewTicketRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    AuthRequestBuilder clone() {
        return AuthRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [AuthRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    AuthRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/auth", pathParameters) ;
    /// Instantiates a new [AuthRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    AuthRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/auth", {RequestInformation.rawUrlKey : rawUrl}) ;
}
