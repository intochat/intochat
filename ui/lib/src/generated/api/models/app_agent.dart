// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './model_selection.dart';

/// auto generated
class AppAgent implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The allowedContracts property
    Iterable<String>? allowedContracts;
    ///  The handle property
    String? handle;
    ///  The instructions property
    String? instructions;
    ///  The memoryScope property
    int? memoryScope;
    ///  The model property
    ModelSelection? model;
    ///  The starters property
    Iterable<String>? starters;
    ///  The tools property
    Iterable<String>? tools;
    ///  The toolSources property
    Iterable<String>? toolSources;
    /// Instantiates a new [AppAgent] and sets the default values.
    AppAgent() :  
        additionalData = {},
        memoryScope = 0;
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppAgent createFromDiscriminatorValue(ParseNode parseNode) {
        return AppAgent();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['allowedContracts'] = (node) => allowedContracts = node.getCollectionOfPrimitiveValues<String>();
        deserializerMap['handle'] = (node) => handle = node.getStringValue();
        deserializerMap['instructions'] = (node) => instructions = node.getStringValue();
        deserializerMap['memoryScope'] = (node) => memoryScope = node.getIntValue();
        deserializerMap['model'] = (node) => model = node.getObjectValue<ModelSelection>(ModelSelection.createFromDiscriminatorValue);
        deserializerMap['starters'] = (node) => starters = node.getCollectionOfPrimitiveValues<String>();
        deserializerMap['tools'] = (node) => tools = node.getCollectionOfPrimitiveValues<String>();
        deserializerMap['toolSources'] = (node) => toolSources = node.getCollectionOfPrimitiveValues<String>();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeCollectionOfPrimitiveValues<String?>('allowedContracts', allowedContracts);
        writer.writeStringValue('handle', handle);
        writer.writeStringValue('instructions', instructions);
        writer.writeIntValue('memoryScope', memoryScope);
        writer.writeObjectValue<ModelSelection>('model', model);
        writer.writeCollectionOfPrimitiveValues<String?>('starters', starters);
        writer.writeCollectionOfPrimitiveValues<String?>('tools', tools);
        writer.writeCollectionOfPrimitiveValues<String?>('toolSources', toolSources);
        writer.writeAdditionalData(additionalData);
    }
}
