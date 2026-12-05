// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './children/children_request_builder.dart';
import './export_/export_request_builder.dart';
import './icon/icon_request_builder.dart';
import './publish/publish_request_builder.dart';
import './request/request_request_builder.dart';
import './rollback/rollback_request_builder.dart';
import './settings/settings_request_builder.dart';
import './signal/signal_request_builder.dart';
import './update/update_request_builder.dart';
import './view/view_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps\{name}
class WithNameItemRequestBuilder
    extends BaseRequestBuilder<WithNameItemRequestBuilder> {
  ///  The children property
  ChildrenRequestBuilder get children {
    return ChildrenRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The export property
  ExportRequestBuilder get export_ {
    return ExportRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The icon property
  IconRequestBuilder get icon {
    return IconRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The publish property
  PublishRequestBuilder get publish {
    return PublishRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The request property
  RequestRequestBuilder get request {
    return RequestRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The rollback property
  RollbackRequestBuilder get rollback {
    return RollbackRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The settings property
  SettingsRequestBuilder get settings {
    return SettingsRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The signal property
  SignalRequestBuilder get signal {
    return SignalRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The update property
  UpdateRequestBuilder get update {
    return UpdateRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The view property
  ViewRequestBuilder get view {
    return ViewRequestBuilder(pathParameters, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  WithNameItemRequestBuilder clone() {
    return WithNameItemRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [WithNameItemRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithNameItemRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps/{name}",
        pathParameters,
      );

  /// Instantiates a new [WithNameItemRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  WithNameItemRequestBuilder.withUrl(
    String rawUrl,
    RequestAdapter requestAdapter,
  ) : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/apps/{name}", {
        RequestInformation.rawUrlKey: rawUrl,
      });

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> deleteAsync([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toDeleteRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toDeleteRequestInformation([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.delete,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<DefaultQueryParameters>(
      requestConfiguration,
      () => DefaultQueryParameters(),
    );
    return requestInfo;
  }

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  RequestInformation toGetRequestInformation([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) {
    var requestInfo = RequestInformation(
      httpMethod: HttpMethod.get,
      urlTemplate: urlTemplate,
      pathParameters: pathParameters,
    );
    requestInfo.configure<DefaultQueryParameters>(
      requestConfiguration,
      () => DefaultQueryParameters(),
    );
    return requestInfo;
  }
}
