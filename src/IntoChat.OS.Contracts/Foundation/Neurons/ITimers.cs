namespace DigitalBrain.Neurons;

public interface ITimers
{
    void Start(string name, TimeSpan due, TimeSpan? period);

    void Start(string name, TimeSpan due, TimeSpan? period, bool keepAlive);

    void Stop(string name);
}
