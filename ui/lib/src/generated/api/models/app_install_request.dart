// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import 'package:uuid/uuid.dart';
import './app_install_request_bindings.dart';
import './app_ref.dart';

/// auto generated
class AppInstallRequest implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The bindings property
    AppInstallRequestBindings? bindings;
    ///  The consent property
    String? consent;
    ///  The name property
    String? name;
    ///  The operationId property
    UuidValue? operationId;
    ///  The ref property
    AppRef? ref;
    /// Instantiates a new [AppInstallRequest] and sets the default values.
    AppInstallRequest() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppInstallRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return AppInstallRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['bindings'] = (node) => bindings = node.getObjectValue<AppInstallRequestBindings>(AppInstallRequestBindings.createFromDiscriminatorValue);
        deserializerMap['consent'] = (node) => consent = node.getStringValue();
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['operationId'] = (node) => operationId = node.getGuidValue();
        deserializerMap['ref'] = (node) => ref = node.getObjectValue<AppRef>(AppRef.createFromDiscriminatorValue);
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeObjectValue<AppInstallRequestBindings>('bindings', bindings);
        writer.writeStringValue('consent', consent);
        writer.writeStringValue('name', name);
        writer.writeUuidValue('operationId', operationId);
        writer.writeObjectValue<AppRef>('ref', ref);
        writer.writeAdditionalData(additionalData);
    }
}
