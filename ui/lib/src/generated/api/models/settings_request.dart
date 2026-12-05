// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './settings_request_connections.dart';
import './settings_request_settings.dart';

/// auto generated
class SettingsRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The connections property
    SettingsRequestConnections? connections;
    ///  The settings property
    SettingsRequestSettings? settings;
    /// Instantiates a new [SettingsRequest] and sets the default values.
    SettingsRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static SettingsRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return SettingsRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['connections'] = (node) => connections = node.getObjectValue<SettingsRequestConnections>(SettingsRequestConnections.createFromDiscriminatorValue);
        deserializerMap['settings'] = (node) => settings = node.getObjectValue<SettingsRequestSettings>(SettingsRequestSettings.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeObjectValue<SettingsRequestConnections>('connections', connections);
        writer.writeObjectValue<SettingsRequestSettings>('settings', settings);
        writer.writeAdditionalData(additionalData);
    }
}
