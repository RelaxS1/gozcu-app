import Foundation

/// Applies the verified SplitCam 1.23 portrait canvas format before the vendor app starts.
/// Only the single-scene settings layout is supported. Existing layers and other settings remain in the archive.
enum SplitCamPortraitProfile {
    enum Result { case applied, alreadyMatches, unsupported }

    static var settingsFile: URL {
        URL.applicationSupportDirectory.appendingPathComponent("SplitCam/SplitCam.settings")
    }

    static func apply(to file: URL, version: String, feed: URL? = nil) throws -> Result {
        guard version == "1.23", FileManager.default.fileExists(atPath: file.path) else { return .unsupported }
        let data = try Data(contentsOf: file)
        var format = PropertyListSerialization.PropertyListFormat.binary
        guard var archive = try PropertyListSerialization.propertyList(from: data, options: [], format: &format)
                as? [String: Any],
              format == .binary, archive["$archiver"] as? String == "NSKeyedArchiver",
              var objects = archive["$objects"] as? [Any] else { return .unsupported }

        guard let top = archive["$top"] as? [String: Any], let rootReference = top["root"],
              let root = object(rootReference, in: objects) as? [String: Any],
              let captureReference = value("captureSettings", in: root, objects: objects),
              let captureIndex = index(captureReference), objects.indices.contains(captureIndex),
              var capture = objects[captureIndex] as? [String: Any],
              var captureValues = capture["NS.objects"] as? [Any],
              let widthSlot = slot("captureWidth", in: capture, objects: objects),
              let heightSlot = slot("captureHeight", in: capture, objects: objects),
              captureValues.indices.contains(widthSlot), captureValues.indices.contains(heightSlot),
              let sourceIndex = objects.firstIndex(where: { $0 as? String == "Use Source" }) else {
            return .unsupported
        }

        let scenes = objects.indices.filter { index in
            guard let value = objects[index] as? [String: Any] else { return false }
            return value["portraitLayout"] != nil && value["landscapeLayout"] != nil && value["uuid"] != nil
        }
        guard scenes.count == 1 else { return .unsupported }

        let portraits = objects.indices.filter { index in
            guard let value = objects[index] as? [String: Any] else { return false }
            return value["layoutOrientation"] as? Int == 1 && value["canvas_width"] is Int &&
                value["canvas_height"] is Int && value["layerManifest"] != nil && value["recordingLayout"] as? Bool == false
        }
        guard portraits.count == 2 else { return .unsupported }
        let layers = portraits.compactMap { objects[$0] as? [String: Any] }
        guard layers.filter({ $0["containerOnly"] as? Bool == true }).count == 1,
              layers.filter({ $0["containerOnly"] as? Bool == false }).count == 1 else { return .unsupported }

        let encoders = objects.indices.filter { index in
            guard let value = objects[index] as? [String: Any] else { return false }
            return value["layoutOrientation"] as? Int == 1 && value["copyFrame"] as? Bool == true &&
                value["videoWidth"] is Int && value["videoHeight"] is Int
        }
        guard let encoderIndex = encoders.first, encoders.count == 1,
              var encoder = objects[encoderIndex] as? [String: Any] else { return .unsupported }

        let profileMatches = layers.allSatisfy({ $0["canvas_width"] as? Int == 720 && $0["canvas_height"] as? Int == 1280
            && $0["frameRate"] as? Double == 30 }) &&
           encoder["videoWidth"] as? Int == 720 && encoder["videoHeight"] as? Int == 1280 &&
           encoder["frameRate"] as? Double == 30 && encoder["customResolution"] as? Bool == false &&
           object(encoder["resolutionOption"], in: objects) as? String == "Use Source" &&
           object(captureValues[widthSlot], in: objects) as? Int == 1280 &&
           object(captureValues[heightSlot], in: objects) as? Int == 720
        var sourceChanged = false
        if let feed {
            guard let live = layers.first(where: { $0["containerOnly"] as? Bool == true }),
                  let change = try attachFeed(feed, live: live, objects: &objects) else { return .unsupported }
            sourceChanged = change
        }
        if profileMatches && !sourceChanged { return .alreadyMatches }

        for (index, var value) in zip(portraits, layers) {
            value["canvas_width"] = 720
            value["canvas_height"] = 1280
            value["frameRate"] = 30.0
            objects[index] = value
        }
        encoder["videoWidth"] = 720
        encoder["videoHeight"] = 1280
        encoder["customResolution"] = false
        encoder["resolutionOption"] = try reference(to: sourceIndex)
        encoder["frameRate"] = 30.0
        objects[encoderIndex] = encoder
        for (slot, dimension) in [(widthSlot, 1280), (heightSlot, 720)] {
            if object(captureValues[slot], in: objects) as? Int == dimension { continue }
            captureValues[slot] = try reference(to: objects.count)
            objects.append(dimension)
        }
        capture["NS.objects"] = captureValues
        objects[captureIndex] = capture
        archive["$objects"] = objects
        let updated = try PropertyListSerialization.data(fromPropertyList: archive, format: .binary, options: 0)
        let backupName = sourceChanged ? "SplitCam.settings.gozcu-before-source" : "SplitCam.settings.gozcu-before-portrait"
        let backup = file.deletingLastPathComponent().appendingPathComponent(backupName)
        if !FileManager.default.fileExists(atPath: backup.path) {
            try data.write(to: backup, options: .withoutOverwriting)
        }
        // Avoid overwriting a change made by SplitCam while the archive was being processed.
        guard try Data(contentsOf: file) == data else { return .unsupported }
        try updated.write(to: file, options: .atomic)
        return .applied
    }
    /// The vendor stores the portrait layer and its manifest in the same objects for the live and editable scene.
    /// Replace only the single existing video layer, preserving the original archive as a separate backup.
    private static func attachFeed(_ feed: URL, live: [String: Any], objects: inout [Any]) throws -> Bool? {
        guard feed.scheme == "http", feed.host == "127.0.0.1",
              let sourceRef = live["savedSourceData"], let sourceIndex = index(sourceRef),
              let manifestRef = live["layerManifest"], let manifestIndex = index(manifestRef),
              var source = object(sourceRef, in: objects) as? [String: Any],
              var manifest = object(manifestRef, in: objects) as? [String: Any],
              let sourceData = source["NS.data"] as? Data,
              var nested = try PropertyListSerialization.propertyList(from: sourceData, options: [], format: nil) as? [String: Any],
              var top = nested["$top"] as? [String: Any],
              var layers = nested["$objects"] as? [Any],
              var entries = manifest["NS.objects"] as? [Any] else { return nil }

        let videoLayers = top.values.compactMap { ref -> Int? in
            guard let layer = object(ref, in: layers) as? [String: Any], layer["videoInput"] != nil else { return nil }
            return index(ref)
        }
        guard videoLayers.count == 1, let layerIndex = videoLayers.first,
              var layer = layers[layerIndex] as? [String: Any],
              let videoRef = layer["videoInput"], let videoIndex = index(videoRef),
              let capture = object(videoRef, in: layers) as? [String: Any],
              let uuid = capture["uuid"], let layerUUID = layer["uuid"],
              let ordered = top["orderedUUIDS"], let orderIndex = index(ordered),
              var order = object(ordered, in: layers) as? [String: Any] else { return nil }

        let captureClass = object(capture["$class"], in: layers) as? [String: Any]
        let captureName = captureClass?["$classname"] as? String
        let browser = "SCCEFBrowserCapture"
        if captureName == browser {
            guard object(layer["name"], in: layers) as? String == "Gözcü Kaynağı" else { return nil }
            if object(capture["webURL"], in: layers) as? String == feed.absoluteString { return false }
            var updatedCapture = capture
            updatedCapture["webURL"] = try append(feed.absoluteString, to: &layers)
            layers[videoIndex] = updatedCapture
        } else {
            guard captureName == "SCVideoFileCapture",
                  let entryRef = entries.first, let entryIndex = index(entryRef),
                  var entry = object(entryRef, in: objects) as? [String: Any],
                  entry["type"] as? Int == 0,
                  entries.dropFirst().allSatisfy({ (object($0, in: objects) as? [String: Any])?["type"] as? Int == 1 })
            else { return nil }

            let classRef = try append(["$classname": browser, "$classes": [browser, "SCCapture", "NSObject"]], to: &layers)
            let address = try append(feed.absoluteString, to: &layers)
            layers[videoIndex] = ["$class": classRef, "uuid": uuid, "webURL": address,
                                  "browser_width": 720, "browser_height": 1280, "contentScale": 1.0]
            layer["mediaType"] = 3
            layer["selectedVideoType"] = try append(browser, to: &layers)
            layer["name"] = try append("Gözcü Kaynağı", to: &layers)
            layer["CAx_pos"] = 360.0
            layer["CAy_pos"] = 640.0
            layer["CAdisplay_width"] = 720.0
            layer["CAdisplay_height"] = 1280.0
            layer["topLevelWidth"] = 720.0
            layer["topLevelHeight"] = 1280.0
            layers[layerIndex] = layer
            top = top.filter { (object($0.value, in: layers) as? [String: Any])?["audioUUID"] == nil }
            order["NS.objects"] = [layerUUID]
            layers[orderIndex] = order
            entry["subtype"] = 3
            entry["videoInputClassName"] = try append(browser, to: &objects)
            objects[entryIndex] = entry
            entries = [entryRef]
            manifest["NS.objects"] = entries
            objects[manifestIndex] = manifest
        }

        nested["$top"] = top
        nested["$objects"] = layers
        source["NS.data"] = try PropertyListSerialization.data(fromPropertyList: nested, format: .binary, options: 0)
        objects[sourceIndex] = source
        return true
    }

    private static func append(_ value: Any, to objects: inout [Any]) throws -> Any {
        let position = objects.count
        objects.append(value)
        return try reference(to: position)
    }

    private static func slot(_ key: String, in dictionary: [String: Any], objects: [Any]) -> Int? {
        (dictionary["NS.keys"] as? [Any])?.firstIndex { object($0, in: objects) as? String == key }
    }

    private static func value(_ key: String, in dictionary: [String: Any], objects: [Any]) -> Any? {
        guard let position = slot(key, in: dictionary, objects: objects),
              let values = dictionary["NS.objects"] as? [Any], values.indices.contains(position) else { return nil }
        return values[position]
    }

    private static func object(_ reference: Any?, in objects: [Any]) -> Any? {
        guard let reference, let position = index(reference), objects.indices.contains(position) else { return nil }
        return objects[position]
    }

    // Foundation represents keyed-archive references as CF$UID when writing XML.
    private static func index(_ reference: Any) -> Int? {
        guard let xml = try? PropertyListSerialization.data(fromPropertyList: ["ref": reference], format: .xml, options: 0)
        else { return nil }
        let text = String(decoding: xml, as: UTF8.self)
        guard let range = text.range(of: #"<key>CF\$UID</key>\s*<integer>\d+</integer>"#, options: .regularExpression),
              let digits = text[range].range(of: #"\d+"#, options: .regularExpression) else { return nil }
        return Int(text[digits])
    }

    private static func reference(to index: Int) throws -> Any {
        let xml = Data("""
        <?xml version="1.0" encoding="UTF-8"?>
        <plist version="1.0"><dict><key>CF$UID</key><integer>\(index)</integer></dict></plist>
        """.utf8)
        return try PropertyListSerialization.propertyList(from: xml, options: [], format: nil)
    }

}
