import ActivityKit
import SwiftUI
import WidgetKit

@available(iOS 16.1, *)
struct IntoChatVoiceActivityAttributes: ActivityAttributes {
  public struct ContentState: Codable, Hashable {
    var persona: String       // "Ino" | "Sizzy" | "Yasya"
    var phase: String         // "Listening" | "Thinking" | "Acting" | "Speaking"
    var activeTool: String?   // e.g. "FigCraft"
  }

  var sessionId: String
}

@available(iOS 16.1, *)
struct IntoChatLiveActivityWidget: Widget {
  var body: some WidgetConfiguration {
    ActivityConfiguration(for: IntoChatVoiceActivityAttributes.self) { context in
      // Lock Screen / Banner Live Activity
      HStack(spacing: 12) {
        Image(systemName: "waveform.circle.fill")
          .font(.system(size: 28, weight: .semibold))
          .foregroundStyle(.teal)
        VStack(alignment: .leading, spacing: 2) {
          Text(context.state.persona)
            .font(.headline)
          Text(phaseLabel(for: context.state))
            .font(.caption)
            .foregroundStyle(.secondary)
        }
        Spacer()
        Link(destination: URL(string: "intochat://voice?action=open")!) {
          Text("Open")
            .font(.caption.weight(.semibold))
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(Color.teal.opacity(0.18), in: Capsule())
        }
        Link(destination: URL(string: "intochat://voice?action=stop")!) {
          Image(systemName: "stop.fill")
            .font(.caption.weight(.bold))
            .padding(8)
            .background(Color.red.opacity(0.18), in: Circle())
            .foregroundStyle(.red)
        }
      }
      .padding(14)
    } dynamicIsland: { context in
      DynamicIsland {
        DynamicIslandExpandedRegion(.leading) {
          Label(context.state.persona, systemImage: "sparkles")
            .font(.caption.weight(.semibold))
        }
        DynamicIslandExpandedRegion(.trailing) {
          Text(context.state.phase)
            .font(.caption2.weight(.medium))
            .foregroundStyle(.teal)
        }
        DynamicIslandExpandedRegion(.bottom) {
          HStack {
            Text(phaseLabel(for: context.state))
              .font(.caption)
              .lineLimit(1)
            Spacer()
            Link("Open", destination: URL(string: "intochat://voice?action=open")!)
              .font(.caption.weight(.semibold))
            Link("Stop", destination: URL(string: "intochat://voice?action=stop")!)
              .font(.caption.weight(.semibold))
              .foregroundStyle(.red)
          }
          .padding(.horizontal, 8)
        }
      } compactLeading: {
        Image(systemName: "sparkles")
          .foregroundStyle(.teal)
      } compactTrailing: {
        Text(context.state.phase)
          .font(.caption2)
      } minimal: {
        Image(systemName: "waveform")
          .foregroundStyle(.teal)
      }
    }
  }

  private func phaseLabel(for state: IntoChatVoiceActivityAttributes.ContentState) -> String {
    if let tool = state.activeTool, !tool.isEmpty {
      return "\(state.phase): \(tool)"
    }
    return state.phase
  }
}
