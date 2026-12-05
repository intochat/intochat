// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './mint/mint_request_builder.dart';
import './redeem/redeem_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \devices\enrollment
class EnrollmentRequestBuilder extends BaseRequestBuilder<EnrollmentRequestBuilder> {
    ///  The mint property
    MintRequestBuilder get mint {
        return MintRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The redeem property
    RedeemRequestBuilder get redeem {
        return RedeemRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    EnrollmentRequestBuilder clone() {
        return EnrollmentRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [EnrollmentRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    EnrollmentRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/devices/enrollment", pathParameters) ;
    /// Instantiates a new [EnrollmentRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    EnrollmentRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/devices/enrollment", {RequestInformation.rawUrlKey : rawUrl}) ;
}
