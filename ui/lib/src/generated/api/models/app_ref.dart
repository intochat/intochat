// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class AppRef implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The app property
    String? app;
    ///  The digest property
    String? digest;
    ///  The publisher property
    String? publisher;
    ///  The version property
    String? version;
    /// Instantiates a new [AppRef] and sets the default values.
    AppRef() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppRef createFromDiscriminatorValue(ParseNode parseNode) {
        return AppRef();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['app'] = (node) => app = node.getStringValue();
        deserializerMap['digest'] = (node) => digest = node.getStringValue();
        deserializerMap['publisher'] = (node) => publisher = node.getStringValue();
        deserializerMap['version'] = (node) => version = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('app', app);
        writer.writeStringValue('digest', digest);
        writer.writeStringValue('publisher', publisher);
        writer.writeStringValue('version', version);
        writer.writeAdditionalData(additionalData);
    }
}
