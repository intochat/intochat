// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class RevokeGrant implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The appId property
    String? appId;
    ///  The grantId property
    String? grantId;
    ///  The id property
    String? id;
    ///  The mode property
    int? mode;
    ///  The semanticTypeId property
    String? semanticTypeId;
    /// Instantiates a new [RevokeGrant] and sets the default values.
    RevokeGrant() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static RevokeGrant createFromDiscriminatorValue(ParseNode parseNode) {
        return RevokeGrant();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['appId'] = (node) => appId = node.getStringValue();
        deserializerMap['grantId'] = (node) => grantId = node.getStringValue();
        deserializerMap['id'] = (node) => id = node.getStringValue();
        deserializerMap['mode'] = (node) => mode = node.getIntValue();
        deserializerMap['semanticTypeId'] = (node) => semanticTypeId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('appId', appId);
        writer.writeStringValue('grantId', grantId);
        writer.writeStringValue('id', id);
        writer.writeIntValue('mode', mode);
        writer.writeStringValue('semanticTypeId', semanticTypeId);
        writer.writeAdditionalData(additionalData);
    }
}
