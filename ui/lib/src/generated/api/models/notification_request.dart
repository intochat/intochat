// ignore_for_file: type=lint
import 'package:microsoft_kiota_abstractions/microsoft_kiota_abstractions.dart';

/// auto generated
class NotificationRequest implements AdditionalDataHolder, Parsable {
    ///  The actionUrl property
    String? actionUrl;
    ///  Stores additional data not described in the OpenAPI description found when deserializing. Can be used for serialization as well.
    @override
    Map<String, Object?> additionalData;
    ///  The body property
    String? body;
    ///  The category property
    String? category;
    ///  The dedupeKey property
    String? dedupeKey;
    ///  The priority property
    int? priority;
    ///  The title property
    String? title;
    /// Instantiates a new [NotificationRequest] and sets the default values.
    NotificationRequest() :  
        additionalData = {},
        priority = 1;
    /// Creates a new instance of the appropriate class based on discriminator value
    ///  [parseNode] The parse node to use to read the discriminator value and create the object
    static NotificationRequest createFromDiscriminatorValue(ParseNode parseNode) {
        return NotificationRequest();
    }
    /// The deserialization information for the current model
    @override
    Map<String, void Function(ParseNode)> getFieldDeserializers() {
        var deserializerMap = <String, void Function(ParseNode)>{};
        deserializerMap['actionUrl'] = (node) => actionUrl = node.getStringValue();
        deserializerMap['body'] = (node) => body = node.getStringValue();
        deserializerMap['category'] = (node) => category = node.getStringValue();
        deserializerMap['dedupeKey'] = (node) => dedupeKey = node.getStringValue();
        deserializerMap['priority'] = (node) => priority = node.getIntValue();
        deserializerMap['title'] = (node) => title = node.getStringValue();
        return deserializerMap;
    }
    /// Serializes information the current object
    ///  [writer] Serialization writer to use to serialize this model
    @override
    void serialize(SerializationWriter writer) {
        writer.writeStringValue('actionUrl', actionUrl);
        writer.writeStringValue('body', body);
        writer.writeStringValue('category', category);
        writer.writeStringValue('dedupeKey', dedupeKey);
        writer.writeIntValue('priority', priority);
        writer.writeStringValue('title', title);
        writer.writeAdditionalData(additionalData);
    }
}
