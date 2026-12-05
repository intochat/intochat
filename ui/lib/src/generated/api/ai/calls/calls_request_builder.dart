// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './item/with_room_item_request_builder.dart';
import './join/join_request_builder.dart';
import './joinByInvite/join_by_invite_request_builder.dart';
import './leave/leave_request_builder.dart';
import './readiness/readiness_request_builder.dart';
import './realtimeSession/realtime_session_request_builder.dart';
import './start/start_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \ai\calls
class CallsRequestBuilder extends BaseRequestBuilder<CallsRequestBuilder> {
    ///  The join property
    JoinRequestBuilder get join {
        return JoinRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The joinByInvite property
    JoinByInviteRequestBuilder get joinByInvite {
        return JoinByInviteRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The leave property
    LeaveRequestBuilder get leave {
        return LeaveRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The readiness property
    ReadinessRequestBuilder get readiness {
        return ReadinessRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The realtimeSession property
    RealtimeSessionRequestBuilder get realtimeSession {
        return RealtimeSessionRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The start property
    StartRequestBuilder get start {
        return StartRequestBuilder(pathParameters, requestAdapter);
    }
    /// Gets an item from the ApiSdk.ai.calls.item collection
    ///  [roomId] Unique identifier of the item
    WithRoomItemRequestBuilder byRoomId(String roomId) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('roomId', () => roomId);
        return WithRoomItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    CallsRequestBuilder clone() {
        return CallsRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [CallsRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    CallsRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/ai/calls", pathParameters) ;
    /// Instantiates a new [CallsRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    CallsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/ai/calls", {RequestInformation.rawUrlKey : rawUrl}) ;
}
