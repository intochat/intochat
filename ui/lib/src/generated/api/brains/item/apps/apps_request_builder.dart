// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

import './connect/connect_request_builder.dart';
import './desktop/desktop_request_builder.dart';
import './import_/import_request_builder.dart';
import './install/install_request_builder.dart';
import './item/with_name_item_request_builder.dart';
import './node/node_request_builder.dart';
import './packages/packages_request_builder.dart';

/// auto generated
/// Builds and executes requests for operations under \brains\{brain-id}\apps
class AppsRequestBuilder extends BaseRequestBuilder<AppsRequestBuilder> {
  ///  The connect property
  ConnectRequestBuilder get connect {
    return ConnectRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The desktop property
  DesktopRequestBuilder get desktop {
    return DesktopRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The import property
  ImportRequestBuilder get import_ {
    return ImportRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The install property
  InstallRequestBuilder get install {
    return InstallRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The node property
  NodeRequestBuilder get node {
    return NodeRequestBuilder(pathParameters, requestAdapter);
  }

  ///  The packages property
  PackagesRequestBuilder get packages {
    return PackagesRequestBuilder(pathParameters, requestAdapter);
  }

  /// Gets an item from the ApiSdk.brains.item.apps.item collection
  ///  [name] Unique identifier of the item
  WithNameItemRequestBuilder byName(String name) {
    var urlTplParams = Map.of(pathParameters);
    urlTplParams.putIfAbsent('name', () => name);
    return WithNameItemRequestBuilder(urlTplParams, requestAdapter);
  }

  /// Clones the requestbuilder.
  @override
  AppsRequestBuilder clone() {
    return AppsRequestBuilder(pathParameters, requestAdapter);
  }

  /// Instantiates a new [AppsRequestBuilder] and sets the default values.
  ///  [pathParameters] Path parameters for the request
  ///  [requestAdapter] The request adapter to use to execute the requests.
  AppsRequestBuilder(
    Map<String, dynamic> pathParameters,
    RequestAdapter requestAdapter,
  ) : super(
        requestAdapter,
        "{+baseurl}/brains/{brain%2Did}/apps",
        pathParameters,
      );

  /// Instantiates a new [AppsRequestBuilder] and sets the default values.
  ///  [rawUrl] The raw URL to use for the request builder.
  ///  [requestAdapter] The request adapter to use to execute the requests.
  AppsRequestBuilder.withUrl(String rawUrl, RequestAdapter requestAdapter)
    : super(requestAdapter, "{+baseurl}/brains/{brain%2Did}/apps", {
        RequestInformation.rawUrlKey: rawUrl,
      });

  ///  [requestConfiguration] Configuration for the request such as headers, query parameters, and middleware options.
  Future<Iterable<int>?> getAsync([
    void Function(RequestConfiguration<DefaultQueryParameters>)?
    requestConfiguration,
  ]) async {
    var requestInfo = toGetRequestInformation(requestConfiguration);
    return await requestAdapter.sendPrimitiveCollection<int>(requestInfo, {});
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
