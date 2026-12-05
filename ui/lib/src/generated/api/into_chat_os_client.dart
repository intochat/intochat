// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import 'package:microsoft_kiota_serialization_form/microsoft_kiota_serialization_form.dart';
import 'package:microsoft_kiota_serialization_json/microsoft_kiota_serialization_json.dart';
import 'package:microsoft_kiota_serialization_multipart/microsoft_kiota_serialization_multipart.dart';
import 'package:microsoft_kiota_serialization_text/microsoft_kiota_serialization_text.dart';
import './agui/agui_request_builder.dart';
import './ai/ai_request_builder.dart';
import './alive/alive_request_builder.dart';
import './artcraft/artcraft_request_builder.dart';
import './auth/auth_request_builder.dart';
import './brains/brains_request_builder.dart';
import './connectors/connectors_request_builder.dart';
import './devices/devices_request_builder.dart';
import './download/download_request_builder.dart';
import './downloads/downloads_request_builder.dart';
import './drain/drain_request_builder.dart';
import './edge/edge_request_builder.dart';
import './google/google_request_builder.dart';
import './health/health_request_builder.dart';
import './identity/identity_request_builder.dart';
import './integrations/integrations_request_builder.dart';
import './item/with_handle_item_request_builder.dart';
import './mcp/mcp_request_builder.dart';
import './ready/ready_request_builder.dart';
import './runtime/runtime_request_builder.dart';
import './secrets/secrets_request_builder.dart';
import './withHandle/with_handle_request_builder.dart';

/// auto generated
/// The main entry point of the SDK, exposes the configuration and the fluent API.
class IntoChatOsClient extends BaseRequestBuilder<IntoChatOsClient> {
    ///  The agui property
    AguiRequestBuilder get agui {
        return AguiRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The ai property
    AiRequestBuilder get ai {
        return AiRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The alive property
    AliveRequestBuilder get alive {
        return AliveRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The artcraft property
    ArtcraftRequestBuilder get artcraft {
        return ArtcraftRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The auth property
    AuthRequestBuilder get auth {
        return AuthRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The brains property
    BrainsRequestBuilder get brains {
        return BrainsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The connectors property
    ConnectorsRequestBuilder get connectors {
        return ConnectorsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The devices property
    DevicesRequestBuilder get devices {
        return DevicesRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The download property
    DownloadRequestBuilder get download {
        return DownloadRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The downloads property
    DownloadsRequestBuilder get downloads {
        return DownloadsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The drain property
    DrainRequestBuilder get drain {
        return DrainRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The edge property
    EdgeRequestBuilder get edge {
        return EdgeRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The google property
    GoogleRequestBuilder get google {
        return GoogleRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The health property
    HealthRequestBuilder get health {
        return HealthRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The identity property
    IdentityRequestBuilder get identity {
        return IdentityRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The integrations property
    IntegrationsRequestBuilder get integrations {
        return IntegrationsRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The mcp property
    McpRequestBuilder get mcp {
        return McpRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The ready property
    ReadyRequestBuilder get ready {
        return ReadyRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The runtime property
    RuntimeRequestBuilder get runtime {
        return RuntimeRequestBuilder(pathParameters, requestAdapter);
    }
    ///  The secrets property
    SecretsRequestBuilder get secrets {
        return SecretsRequestBuilder(pathParameters, requestAdapter);
    }
    /// Gets an item from the ApiSdk.item collection
    ///  [handle] Unique identifier of the item
    WithHandleItemRequestBuilder byHandle(String handle) {
        var urlTplParams = Map.of(pathParameters);
        urlTplParams.putIfAbsent('handle', () => handle);
        return WithHandleItemRequestBuilder(urlTplParams, requestAdapter);
    }
    /// Clones the requestbuilder.
    @override
    IntoChatOsClient clone() {
        return IntoChatOsClient(requestAdapter);
    }
    /// Instantiates a new [IntoChatOsClient] and sets the default values.
    ///  [requestAdapter] The request adapter to use to execute the requests.
    IntoChatOsClient(RequestAdapter requestAdapter) : super(requestAdapter, "{+baseurl}", {}) {
        ApiClientBuilder.registerDefaultSerializer(JsonSerializationWriterFactory.new);
        ApiClientBuilder.registerDefaultSerializer(TextSerializationWriterFactory.new);
        ApiClientBuilder.registerDefaultSerializer(FormSerializationWriterFactory.new);
        ApiClientBuilder.registerDefaultSerializer(MultipartSerializationWriterFactory.new);
        ApiClientBuilder.registerDefaultDeserializer(JsonParseNodeFactory.new);
        ApiClientBuilder.registerDefaultDeserializer(FormParseNodeFactory.new);
        ApiClientBuilder.registerDefaultDeserializer(TextParseNodeFactory.new);
        if (requestAdapter.baseUrl == null || requestAdapter.baseUrl!.isEmpty) {
            requestAdapter.baseUrl = 'http://localhost:5310';
        }
        pathParameters['baseurl'] = requestAdapter.baseUrl;
    }
    /// Builds and executes requests for operations under \@{handle}
    ///  [handle] The path parameter: handle
    WithHandleRequestBuilder withHandle(String handle) {
        return WithHandleRequestBuilder(pathParameters, requestAdapter, handle);
    }
}
