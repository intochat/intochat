// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './enroll/enroll_request_builder.dart';
import './leave/leave_request_builder.dart';
import './pending/pending_request_builder.dart';
import './status/status_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\devices\link
class LinkRequestBuilder extends BaseRequestBuilder<LinkRequestBuilder> {
  ///  The enroll property
  EnrollRequestBuilder get enroll {
    return EnrollRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The leave property
  LeaveRequestBuilder get leave {
    return LeaveRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The pending property
  PendingRequestBuilder get pending {
    return PendingRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The status property
  StatusRequestBuilder get status {
    return StatusRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  LinkRequestBuilder clone() {
    return LinkRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [LinkRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  LinkRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/devices/link",
        pathParameters,
      );

  /// Instantiates a new [LinkRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  LinkRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/devices/link", {
        RequestInformation.rawUrlKey: rawUrl,
      });
}
