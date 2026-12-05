// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './brains/brains_request_builder.dart';
import './claim/claim_request_builder.dart';
import './login/login_request_builder.dart';
import './logout/logout_request_builder.dart';
import './register/register_request_builder.dart';
import './residency/residency_request_builder.dart';
import './session/session_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \identity
class IdentityRequestBuilder extends BaseRequestBuilder<IdentityRequestBuilder> {
    ///  The brains property
    BrainsRequestBuilder get brains {
        return BrainsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The claim property
    ClaimRequestBuilder get claim {
        return ClaimRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The login property
    LoginRequestBuilder get login {
        return LoginRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The logout property
    LogoutRequestBuilder get logout {
        return LogoutRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The register property
    RegisterRequestBuilder get register {
        return RegisterRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The residency property
    ResidencyRequestBuilder get residency {
        return ResidencyRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The session property
    SessionRequestBuilder get session {
        return SessionRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    IdentityRequestBuilder clone() {
        return IdentityRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [IdentityRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    IdentityRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/identity", pathParameters) ;
    /// Instantiates a new [IdentityRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    IdentityRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/identity", {RequestInformation.rawUrlKey : rawUrl}) ;
}
