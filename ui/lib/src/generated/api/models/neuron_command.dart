// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class NeuronCommand implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The app property
    String? app;
    ///  The expectedRevision property
    int? expectedRevision;
    ///  The operationId property
    String? operationId;
    /// Instantiates a new [NeuronCommand] and sets the default values.
    NeuronCommand() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static NeuronCommand createFromDiscriminatorValue(ParseNode parseNode) {
        return NeuronCommand();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['app'] = (node) => app = node.getStringValue();
        deserializerMap['expectedRevision'] = (node) => expectedRevision = node.getIntValue();
        deserializerMap['operationId'] = (node) => operationId = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('app', app);
        writer.writeIntValue('expectedRevision', expectedRevision);
        writer.writeStringValue('operationId', operationId);
        writer.writeAdditionalData(additionalData);
    }
}
