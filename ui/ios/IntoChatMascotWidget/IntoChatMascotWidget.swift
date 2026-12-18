import SwiftUI
import WidgetKit

/// Shared App Group state synced from IntoChat OS Flutter shell.
struct MascotWidgetState {
  let persona: String      // "Ino" | "Sizzy" | "Yasya"
  let status: String       // "Ready" | "Listening" | "Thinking" | "Acting"
  let activeTool: String?

  static let appGroupId = "group.io.intochat.os"

  static func load() -> MascotWidgetState {
    let defaults = UserDefaults(suiteName: appGroupId)
    let persona = defaults?.string(forKey: "mascot.persona") ?? "Ino"
    let status = defaults?.string(forKey: "mascot.status") ?? "Ready"
    let activeTool = defaults?.string(forKey: "mascot.activeTool")
    return MascotWidgetState(persona: persona, status: status, activeTool: activeTool)
  }

  var symbolName: String {
    switch persona.lowercased() {
    case "sizzy": return "bolt.circle.fill"
    case "yasya": return "sparkles.rectangle.stack.fill"
    default: return "sparkles"
    }
  }

  var accentColor: Color {
    switch persona.lowercased() {
    case "sizzy": return Color(red: 0.90, green: 0.45, blue: 0.25)
    case "yasya": return Color(red: 0.42, green: 0.36, blue: 0.85)
    default: return Color(red: 0.14, green: 0.48, blue: 0.42)
    }
  }

  var voiceDeepLink: URL {
    URL(string: "intochat://voice?persona=\(persona.lowercased())")!
  }

  var chatDeepLink: URL {
    URL(string: "intochat://chat?persona=\(persona.lowercased())")!
  }
}

struct MascotTimelineEntry: TimelineEntry {
  let date: Date
  let state: MascotWidgetState
}

struct MascotTimelineProvider: TimelineProvider {
  func placeholder(in context: Context) -> MascotTimelineEntry {
    MascotTimelineEntry(
      date: Date(),
      state: MascotWidgetState(persona: "Ino", status: "Ready", activeTool: nil)
    )
  }

  func getSnapshot(in context: Context, completion: @escaping (MascotTimelineEntry) -> Void) {
    completion(MascotTimelineEntry(date: Date(), state: MascotWidgetState.load()))
  }

  func getTimeline(in context: Context, completion: @escaping (Timeline<MascotTimelineEntry>) -> Void) {
    let entry = MascotTimelineEntry(date: Date(), state: MascotWidgetState.load())
    let nextRefresh = Calendar.current.date(byAdding: .minute, value: 15, to: Date()) ?? Date().addingTimeInterval(900)
    completion(Timeline(entries: [entry], policy: .after(nextRefresh)))
  }
}

struct IntoChatMascotWidgetEntryView: View {
  @Environment(\.widgetFamily) private var family
  let entry: MascotTimelineEntry

  var body: some View {
    switch family {
    case .accessoryCircular:
      ZStack {
        AccessoryWidgetBackground()
        Image(systemName: entry.state.symbolName)
          .font(.system(size: 22, weight: .semibold))
      }
      .widgetURL(entry.state.voiceDeepLink)

    case .systemMedium:
      HStack(spacing: 14) {
        VStack(alignment: .leading, spacing: 6) {
          HStack(spacing: 8) {
            Image(systemName: entry.state.symbolName)
              .font(.system(size: 22, weight: .semibold))
              .foregroundStyle(entry.state.accentColor)
            Text(entry.state.persona)
              .font(.headline)
          }
          Text(entry.state.activeTool ?? entry.state.status)
            .font(.caption)
            .foregroundStyle(.secondary)
            .lineLimit(2)
          Spacer(minLength: 0)
        }
        Spacer(minLength: 0)
        VStack(spacing: 8) {
          Link(destination: entry.state.voiceDeepLink) {
            Label("Voice", systemImage: "mic.fill")
              .font(.caption.weight(.semibold))
              .frame(maxWidth: .infinity)
              .padding(.vertical, 8)
              .background(entry.state.accentColor.opacity(0.16), in: Capsule())
          }
          Link(destination: entry.state.chatDeepLink) {
            Label("Chat", systemImage: "bubble.left.fill")
              .font(.caption.weight(.semibold))
              .frame(maxWidth: .infinity)
              .padding(.vertical, 8)
              .background(Color.secondary.opacity(0.14), in: Capsule())
          }
        }
        .frame(width: 108)
      }
      .padding(14)

    default:
      VStack(alignment: .leading, spacing: 8) {
        HStack {
          Image(systemName: entry.state.symbolName)
            .font(.system(size: 24, weight: .semibold))
            .foregroundStyle(entry.state.accentColor)
          Spacer()
          Text(entry.state.status)
            .font(.caption2.weight(.medium))
            .foregroundStyle(.secondary)
        }
        Text(entry.state.persona)
          .font(.headline)
        Spacer(minLength: 0)
        HStack(spacing: 8) {
          Link(destination: entry.state.voiceDeepLink) {
            Image(systemName: "mic.fill")
              .frame(maxWidth: .infinity)
              .padding(.vertical, 6)
              .background(entry.state.accentColor.opacity(0.16), in: Capsule())
          }
          Link(destination: entry.state.chatDeepLink) {
            Image(systemName: "bubble.left.fill")
              .frame(maxWidth: .infinity)
              .padding(.vertical, 6)
              .background(Color.secondary.opacity(0.14), in: Capsule())
          }
        }
      }
      .padding(12)
    }
  }
}

struct IntoChatMascotWidget: Widget {
  static let kind = "IntoChatMascotWidget"

  var body: some WidgetConfiguration {
    StaticConfiguration(kind: Self.kind, provider: MascotTimelineProvider()) { entry in
      IntoChatMascotWidgetEntryView(entry: entry)
    }
    .configurationDisplayName("IntoChat Companion")
    .description("1-tap voice and chat with Ino, Sizzy, or Yasya.")
    .supportedFamilies([.systemSmall, .systemMedium, .accessoryCircular])
  }
}

@main
struct IntoChatMascotWidgetBundle: WidgetBundle {
  var body: some Widget {
    IntoChatMascotWidget()
    if #available(iOS 16.1, *) {
      IntoChatLiveActivityWidget()
    }
  }
}
