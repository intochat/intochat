// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class SandboxInvokeRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The argsJson property
    String? argsJson;
    ///  The contract property
    String? contract;
    ///  The method property
    String? method;
    ///  The slot property
    String? slot;
    /// Instantiates a new [SandboxInvokeRequest] and sets the default values.
    SandboxInvokeRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static SandboxInvokeRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return SandboxInvokeRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['argsJson'] = (node) => argsJson = node.getStringValue();
        deserializerMap['contract'] = (node) => contract = node.getStringValue();
        deserializerMap['method'] = (node) => method = node.getStringValue();
        deserializerMap['slot'] = (node) => slot = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('argsJson', argsJson);
        writer.writeStringValue('contract', contract);
        writer.writeStringValue('method', method);
        writer.writeStringValue('slot', slot);
        writer.writeAdditionalData(additionalData);
    }
}
