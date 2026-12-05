// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './attachments/attachments_request_builder.dart';
import './calls/calls_request_builder.dart';
import './modelsRequests/models_request_builder.dart';
import './speech/speech_request_builder.dart';
import './talk/talk_request_builder.dart';
import './transcriptions/transcriptions_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \ai
class AiRequestBuilder extends BaseRequestBuilder<AiRequestBuilder> {
    ///  The attachments property
    AttachmentsRequestBuilder get attachments {
        return AttachmentsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The calls property
    CallsRequestBuilder get calls {
        return CallsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The models property
    ModelsRequestBuilder get models {
        return ModelsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The speech property
    SpeechRequestBuilder get speech {
        return SpeechRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The talk property
    TalkRequestBuilder get talk {
        return TalkRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The transcriptions property
    TranscriptionsRequestBuilder get transcriptions {
        return TranscriptionsRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    AiRequestBuilder clone() {
        return AiRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [AiRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    AiRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/ai", pathParameters) ;
    /// Instantiates a new [AiRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    AiRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/ai", {RequestInformation.rawUrlKey : rawUrl}) ;
}
