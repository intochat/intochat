// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './command/command_request_builder.dart';
import './item_Escaped/item_escaped_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\workspace
class WorkspaceRequestBuilder
    extends BaseRequestBuilder<WorkspaceRequestBuilder> {
  ///  The command property
  CommandRequestBuilder get command {
    return CommandRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The item property
  ItemEscapedRequestBuilder get item {
    return ItemEscapedRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WorkspaceRequestBuilder clone() {
    return WorkspaceRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WorkspaceRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WorkspaceRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/workspace",
        pathParameters,
      );

  /// Instantiates a new [WorkspaceRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WorkspaceRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/workspace", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
