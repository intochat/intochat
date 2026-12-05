// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class Grant implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The appId property
    String? appId;
    ///  The conversationId property
    String? conversationId;
    ///  The delegable property
    bool? delegable;
    ///  The expires property
    DateTime? expires;
    ///  The grantedAt property
    DateTime? grantedAt;
    ///  The grantee property
    String? grantee;
    ///  The id property
    String? id;
    ///  The mode property
    int? mode;
    ///  The owner property
    String? owner;
    ///  The revoked property
    bool? revoked;
    ///  The scope property
    String? scope;
    ///  The semanticTypeId property
    String? semanticTypeId;
    ///  The target property
    String? target;
    ///  The targetNeuronKey property
    String? targetNeuronKey;
    ///  The workspaceId property
    String? workspaceId;
    /// Instantiates a new [Grant] and sets the default values.
    Grant() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static Grant createFromDiscriminatorValue(ParseNode parseNode) {
        return Grant();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['appId'] = (node) => appId = node.getStringValue();
        deserializerMap['conversationId'] = (node) => conversationId = node.getStringValue();
        deserializerMap['delegable'] = (node) => delegable = node.getBoolValue();
        deserializerMap['expires'] = (node) => expires = node.getDateTimeValue();
        deserializerMap['grantedAt'] = (node) => grantedAt = node.getDateTimeValue();
        deserializerMap['grantee'] = (node) => grantee = node.getStringValue();
        deserializerMap['id'] = (node) => id = node.getStringValue();
        deserializerMap['mode'] = (node) => mode = node.getIntValue();
        deserializerMap['owner'] = (node) => owner = node.getStringValue();
        deserializerMap['revoked'] = (node) => revoked = node.getBoolValue();
        deserializerMap['scope'] = (node) => scope = node.getStringValue();
        deserializerMap['semanticTypeId'] = (node) => semanticTypeId = node.getStringValue();
        deserializerMap['target'] = (node) => target = node.getStringValue();
        deserializerMap['targetNeuronKey'] = (node) => targetNeuronKey = node.getStringValue();
        deserializerMap['workspaceId'] = (node) => workspaceId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('appId', appId);
        writer.writeStringValue('conversationId', conversationId);
        writer.writeBoolValue('delegable', value:delegable);
        writer.writeDateTimeValue('expires', expires);
        writer.writeDateTimeValue('grantedAt', grantedAt);
        writer.writeStringValue('grantee', grantee);
        writer.writeStringValue('id', id);
        writer.writeIntValue('mode', mode);
        writer.writeStringValue('owner', owner);
        writer.writeBoolValue('revoked', value:revoked);
        writer.writeStringValue('scope', scope);
        writer.writeStringValue('semanticTypeId', semanticTypeId);
        writer.writeStringValue('target', target);
        writer.writeStringValue('targetNeuronKey', targetNeuronKey);
        writer.writeStringValue('workspaceId', workspaceId);
        writer.writeAdditionalData(additionalData);
    }
}
