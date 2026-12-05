// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './configure_registration_input_values.dart';

/// auto generated
class ConfigureRegistrationInput implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The values property
    ConfigureRegistrationInputValues? values;
    /// Instantiates a new [ConfigureRegistrationInput] and sets the default values.
    ConfigureRegistrationInput() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static ConfigureRegistrationInput createFromDiscriminatorValue(ParseNode parseNode) {
        return ConfigureRegistrationInput();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['values'] = (node) => values = node.getObjectValue<ConfigureRegistrationInputValues>(ConfigureRegistrationInputValues.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeObjectValue<ConfigureRegistrationInputValues>('values', values);
        writer.writeAdditionalData(additionalData);
    }
}
