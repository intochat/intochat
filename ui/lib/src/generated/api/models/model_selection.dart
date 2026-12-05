// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class ModelSelection implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The maxOutputTokens property
    int? maxOutputTokens;
    ///  The model property
    String? model;
    ///  The reasoning property
    String? reasoning;
    /// Instantiates a new [ModelSelection] and sets the default values.
    ModelSelection() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static ModelSelection createFromDiscriminatorValue(ParseNode parseNode) {
        return ModelSelection();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['maxOutputTokens'] = (node) => maxOutputTokens = node.getIntValue();
        deserializerMap['model'] = (node) => model = node.getStringValue();
        deserializerMap['reasoning'] = (node) => reasoning = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeIntValue('maxOutputTokens', maxOutputTokens);
        writer.writeStringValue('model', model);
        writer.writeStringValue('reasoning', reasoning);
        writer.writeAdditionalData(additionalData);
    }
}
