namespace DigitalBrain.Neurons;

public interface IReminders
{
    Task Start(string name, TimeSpan due, TimeSpan period);

    Task Stop(string name);

    Task<IReadOnlyList<string>> Names();
}
