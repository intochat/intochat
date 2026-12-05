// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class WorkspaceCommandRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The appId property
    String? appId;
    ///  The operation property
    String? operation;
    ///  The pinned property
    bool? pinned;
    ///  The tabIndex property
    int? tabIndex;
    ///  The target property
    String? target;
    ///  The windowId property
    String? windowId;
    /// Instantiates a new [WorkspaceCommandRequest] and sets the default values.
    WorkspaceCommandRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static WorkspaceCommandRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return WorkspaceCommandRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['appId'] = (node) => appId = node.getStringValue();
        deserializerMap['operation'] = (node) => operation = node.getStringValue();
        deserializerMap['pinned'] = (node) => pinned = node.getBoolValue();
        deserializerMap['tabIndex'] = (node) => tabIndex = node.getIntValue();
        deserializerMap['target'] = (node) => target = node.getStringValue();
        deserializerMap['windowId'] = (node) => windowId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('appId', appId);
        writer.writeStringValue('operation', operation);
        writer.writeBoolValue('pinned', value:pinned);
        writer.writeIntValue('tabIndex', tabIndex);
        writer.writeStringValue('target', target);
        writer.writeStringValue('windowId', windowId);
        writer.writeAdditionalData(additionalData);
    }
}
