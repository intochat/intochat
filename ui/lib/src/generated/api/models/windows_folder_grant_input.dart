// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class WindowsFolderGrantInput implements AdditionalDataHolder, Parsable {
    ///  The access property
    int? access;
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The appKey property
    String? appKey;
    ///  The enabled property
    bool? enabled;
    ///  The hostPath property
    String? hostPath;
    ///  The slot property
    String? slot;
    /// Instantiates a new [WindowsFolderGrantInput] and sets the default values.
    WindowsFolderGrantInput() :  
        additionalData = {},
        access = 0,
        enabled = true;
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static WindowsFolderGrantInput createFromDiscriminatorValue(ParseNode parseNode) {
        return WindowsFolderGrantInput();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['access'] = (node) => access = node.getIntValue();
        deserializerMap['appKey'] = (node) => appKey = node.getStringValue();
        deserializerMap['enabled'] = (node) => enabled = node.getBoolValue();
        deserializerMap['hostPath'] = (node) => hostPath = node.getStringValue();
        deserializerMap['slot'] = (node) => slot = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeIntValue('access', access);
        writer.writeStringValue('appKey', appKey);
        writer.writeBoolValue('enabled', value:enabled);
        writer.writeStringValue('hostPath', hostPath);
        writer.writeStringValue('slot', slot);
        writer.writeAdditionalData(additionalData);
    }
}
