// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';
import './app_package_needs.dart';
import './app_source_file.dart';

/// auto generated
class AppPackage implements AdditionalDataHolder, Parsable {
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The author property
    String? author;
    ///  The category property
    String? category;
    ///  The defaultSettingsJson property
    String? defaultSettingsJson;
    ///  The digest property
    String? digest;
    ///  The icon property
    String? icon;
    ///  The key property
    String? key;
    ///  The needs property
    AppPackageNeeds? needs;
    ///  The sourceFiles property
    Iterable<AppSourceFile>? sourceFiles;
    ///  The summary property
    String? summary;
    ///  The title property
    String? title;
    ///  The version property
    String? version;
    /// Instantiates a new [AppPackage] and sets the default values.
    AppPackage() :  
        additionalData = {};
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static AppPackage createFromDiscriminatorValue(ParseNode parseNode) {
        return AppPackage();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['author'] = (node) => author = node.getStringValue();
        deserializerMap['category'] = (node) => category = node.getStringValue();
        deserializerMap['defaultSettingsJson'] = (node) => defaultSettingsJson = node.getStringValue();
        deserializerMap['digest'] = (node) => digest = node.getStringValue();
        deserializerMap['icon'] = (node) => icon = node.getStringValue();
        deserializerMap['key'] = (node) => key = node.getStringValue();
        deserializerMap['needs'] = (node) => needs = node.getObjectValue<AppPackageNeeds>(AppPackageNeeds.createFromDiscriminatorValue);
        deserializerMap['sourceFiles'] = (node) => sourceFiles = node.getCollectionOfObjectValues<AppSourceFile>(AppSourceFile.createFromDiscriminatorValue);
        deserializerMap['summary'] = (node) => summary = node.getStringValue();
        deserializerMap['title'] = (node) => title = node.getStringValue();
        deserializerMap['version'] = (node) => version = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('author', author);
        writer.writeStringValue('category', category);
        writer.writeStringValue('defaultSettingsJson', defaultSettingsJson);
        writer.writeStringValue('digest', digest);
        writer.writeStringValue('icon', icon);
        writer.writeStringValue('key', key);
        writer.writeObjectValue<AppPackageNeeds>('needs', needs);
        writer.writeCollectionOfObjectValues<AppSourceFile>('sourceFiles', sourceFiles);
        writer.writeStringValue('summary', summary);
        writer.writeStringValue('title', title);
        writer.writeStringValue('version', version);
        writer.writeAdditionalData(additionalData);
    }
}
