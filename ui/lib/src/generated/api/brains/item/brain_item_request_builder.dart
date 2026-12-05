// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './act/act_request_builder.dart';
import './apps/apps_request_builder.dart';
import './back/back_request_builder.dart';
import './browsers/browsers_request_builder.dart';
import './close/close_request_builder.dart';
import './compute/compute_request_builder.dart';
import './confirmations/confirmations_request_builder.dart';
import './connections/connections_request_builder.dart';
import './devices/devices_request_builder.dart';
import './entries/entries_request_builder.dart';
import './grants/grants_request_builder.dart';
import './home/home_request_builder.dart';
import './integrations/integrations_request_builder.dart';
import './journal/journal_request_builder.dart';
import './management/management_request_builder.dart';
import './mcp/mcp_request_builder.dart';
import './notifications/notifications_request_builder.dart';
import './reports/reports_request_builder.dart';
import './show_/show_request_builder.dart';
import './storage/storage_request_builder.dart';
import './studios/studios_request_builder.dart';
import './windows/windows_request_builder.dart';
import './workspace/workspace_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}
class BrainItemRequestBuilder extends BaseRequestBuilder<BrainItemRequestBuilder> {
    ///  The act property
    ActRequestBuilder get act {
        return ActRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The apps property
    AppsRequestBuilder get apps {
        return AppsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The back property
    BackRequestBuilder get back {
        return BackRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The browsers property
    BrowsersRequestBuilder get browsers {
        return BrowsersRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The close property
    CloseRequestBuilder get close {
        return CloseRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The compute property
    ComputeRequestBuilder get compute {
        return ComputeRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The confirmations property
    ConfirmationsRequestBuilder get confirmations {
        return ConfirmationsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The connections property
    ConnectionsRequestBuilder get connections {
        return ConnectionsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The devices property
    DevicesRequestBuilder get devices {
        return DevicesRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The entries property
    EntriesRequestBuilder get entries {
        return EntriesRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The grants property
    GrantsRequestBuilder get grants {
        return GrantsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The home property
    HomeRequestBuilder get home {
        return HomeRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The integrations property
    IntegrationsRequestBuilder get integrations {
        return IntegrationsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The journal property
    JournalRequestBuilder get journal {
        return JournalRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The management property
    ManagementRequestBuilder get management {
        return ManagementRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The mcp property
    McpRequestBuilder get mcp {
        return McpRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The notifications property
    NotificationsRequestBuilder get notifications {
        return NotificationsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The reports property
    ReportsRequestBuilder get reports {
        return ReportsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The show property
    ShowRequestBuilder get show_ {
        return ShowRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The storage property
    StorageRequestBuilder get storage {
        return StorageRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The studios property
    StudiosRequestBuilder get studios {
        return StudiosRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The windows property
    WindowsRequestBuilder get windows {
        return WindowsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The workspace property
    WorkspaceRequestBuilder get workspace {
        return WorkspaceRequestBuilder(pathParameters, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    BrainItemRequestBuilder clone() {
        return BrainItemRequestBuilder(pathParameters, requestAdapter);
    }
    /// Instantiates a new [BrainItemRequestBuilder] and sets the default values.
    ///  [pathParameters] Path parameters for the request
    ///  [requestAdapter] The request adapter to use to execute the requests.
    BrainItemRequestBuilder(Map<String, dynamic> pathParameters, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}", pathParameters) ;
    /// Instantiates a new [BrainItemRequestBuilder] and sets the default values.
    ///  [rawUrl] The raw URL to use for the request builder.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    BrainItemRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}", {RequestInformation.rawUrlKey : rawUrl}) ;
    ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
    Future<Iterable<int>?> getAsync([void Function(RequestConfiguration<DefaultQueryParameters>)? requestConfiguration]) async {
        var requestInfo = toGetRequestInformation(requestConfiguration);
        return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
    }
    ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
    RequestInformation toGetRequestInformation([void Function(RequestConfiguration<DefaultQueryParameters>)? requestConfiguration]) {
        var requestInfo = RequestInformation(httpMethod : HttpMethod.get, urlTemplate : urlTemplate, pathParameters :  pathParameters);
        requestInfo.configure<DefaultQueryParameters>(requestConfiguration, () => DefaultQueryParameters());
        return requestInfo;
    }
}
