// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class AppSlotSpec implements AdditionalDataHolder, Parsable {
    ///  The access property
    int? access;
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The contract property
    String? contract;
    ///  The defaultPath property
    String? defaultPath;
    ///  The description property
    String? description;
    ///  The name property
    String? name;
    ///  The required property
    bool? required_;
    /// Instantiates a new [AppSlotSpec] and sets the default values.
    AppSlotSpec() :  
        additionalData = {},
        access = 0,
        defaultPath = '',
        description = '',
        required_ = true;
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppSlotSpec createFromDiscriminatorValue(ParseNode parseNode) {
        return AppSlotSpec();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['access'] = (node) => access = node.getIntValue();
        deserializerMap['contract'] = (node) => contract = node.getStringValue();
        deserializerMap['defaultPath'] = (node) => defaultPath = node.getStringValue();
        deserializerMap['description'] = (node) => description = node.getStringValue();
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['required'] = (node) => required_ = node.getBoolValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeIntValue('access', access);
        writer.writeStringValue('contract', contract);
        writer.writeStringValue('defaultPath', defaultPath);
        writer.writeStringValue('description', description);
        writer.writeStringValue('name', name);
        writer.writeBoolValue('required', value:required_);
        writer.writeAdditionalData(additionalData);
    }
}
