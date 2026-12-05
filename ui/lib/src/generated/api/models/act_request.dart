// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ActRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The args property
    UntypedNode? args;
    ///  The neuron property
    String? neuron;
    ///  The signal property
    String? signal;
    ///  The target property
    String? target;
    ///  The value property
    String? value;
    /// Instantiates a new [ActRequest] and sets the default values.
    ActRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static ActRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return ActRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['args'] = (node) => args = node.getObjectValue<UntypedNode>(UntypedNode.createFromDiscriminatorValue);
        deserializerMap['neuron'] = (node) => neuron = node.getStringValue();
        deserializerMap['signal'] = (node) => signal = node.getStringValue();
        deserializerMap['target'] = (node) => target = node.getStringValue();
        deserializerMap['value'] = (node) => value = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeObjectValue<UntypedNode>('args', args);
        writer.writeStringValue('neuron', neuron);
        writer.writeStringValue('signal', signal);
        writer.writeStringValue('target', target);
        writer.writeStringValue('value', value);
        writer.writeAdditionalData(additionalData);
    }
}
