using DigitalBrain.UI;

namespace DigitalBrain.Testing.Views;

public sealed record ViewFixture(string AppId, string Scenario, View? Side, View? Main);

public sealed class ViewFixtureMismatchException(string message) : Exception(message);
