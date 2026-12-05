// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './app_bundle_files.dart';
import './app_manifest.dart';

/// auto generated
class AppBundle implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The compiledType property
    String? compiledType;
    ///  The files property
    AppBundleFiles? files;
    ///  The manifest property
    AppManifest? manifest;
    ///  The name property
    String? name;
    ///  The spec property
    String? spec;
    ///  The version property
    String? version;
    /// Instantiates a new [AppBundle] and sets the default values.
    AppBundle() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppBundle createFromDiscriminatorValue(ParseNode parseNode) {
        return AppBundle();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['compiledType'] = (node) => compiledType = node.getStringValue();
        deserializerMap['files'] = (node) => files = node.getObjectValue<AppBundleFiles>(AppBundleFiles.createFromDiscriminatorValue);
        deserializerMap['manifest'] = (node) => manifest = node.getObjectValue<AppManifest>(AppManifest.createFromDiscriminatorValue);
        deserializerMap['name'] = (node) => name = node.getStringValue();
        deserializerMap['spec'] = (node) => spec = node.getStringValue();
        deserializerMap['version'] = (node) => version = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('compiledType', compiledType);
        writer.writeObjectValue<AppBundleFiles>('files', files);
        writer.writeObjectValue<AppManifest>('manifest', manifest);
        writer.writeStringValue('name', name);
        writer.writeStringValue('spec', spec);
        writer.writeStringValue('version', version);
        writer.writeAdditionalData(additionalData);
    }
}
