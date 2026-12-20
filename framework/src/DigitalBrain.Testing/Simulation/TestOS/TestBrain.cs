namespace DigitalBrain.Testing;

public static class TestBrain
{
    public static TestOS Local(Action<TestOSOptions>? configure = null) => TestOS.Local(configure);
}
