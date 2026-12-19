using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Time.Reminders.Signals;
using IntoChat.OS.Modules.Time.Timers.Signals;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Time.Reminders
{
    [Neuron("reminder")]
    internal sealed class ReminderNeuron(IBrainCapabilityPolicy? capabilityPolicy = null) : Neuron, IReminder
    {
        private const string Name = "tick";
        private const string RetiredJob = "job";

        public async Task Start(TimeSpan dueTime, TimeSpan period)
        {
            if (capabilityPolicy is not null)
            {
                var decision = await capabilityPolicy.EvaluateAsync(Id.Brain.Value, BrainCapability.BackgroundAutomation, Id.ToString()).ConfigureAwait(true);
                if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
            }
            if (dueTime < TimeSpan.Zero || dueTime > Timers.TimerNeuron.MaximumDelay) { throw new ArgumentOutOfRangeException(nameof(dueTime)); }
            if (period <= TimeSpan.Zero || period > Timers.TimerNeuron.MaximumDelay) { throw new ArgumentOutOfRangeException(nameof(period)); }
            await Context.Reminders.Start(Name, dueTime, period).ConfigureAwait(true);
        }

        public Task Stop() => Context.Reminders.Stop(Name);

        protected override async Task OnReminder(string name, CancellationToken cancellationToken)
        {
            if (name == Name) { await Publish(new ReminderTick(Id, Context.Time.GetUtcNow())).ConfigureAwait(true); }
            else if (name == RetiredJob) { await Context.Reminders.Stop(name).ConfigureAwait(true); }
        }
    }
}

namespace IntoChat.OS.Modules.Time.Timers
{
    [Neuron("timer")]
    internal sealed class TimerNeuron(IOptions<TimeModuleOptions>? options = null, IBrainCapabilityPolicy? capabilityPolicy = null) : Neuron, ITimer
    {
        private const string Schedule = "schedule";
        internal const int MaxConsecutiveFailures = 3;
        internal static readonly TimeSpan MaximumDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        internal static readonly TimeSpan DefaultMinimumProductionPeriod = TimeSpan.FromSeconds(1);
        private bool _running;
        private bool _once;
        private int _failures;

        public async Task Start(TimeSpan dueTime, TimeSpan? period = null)
        {
            if (capabilityPolicy is not null)
            {
                var decision = await capabilityPolicy.EvaluateAsync(Id.Brain.Value, BrainCapability.BackgroundAutomation, Id.ToString()).ConfigureAwait(true);
                if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
            }
            ValidateDelay(dueTime, period);
            Context.Timers.Start(Schedule, dueTime, period);
            _running = true;
            _once = period is null;
            _failures = 0;
        }

        private void ValidateDelay(TimeSpan dueTime, TimeSpan? period)
        {
            if (dueTime < TimeSpan.Zero || dueTime > MaximumDelay) { throw new ArgumentOutOfRangeException(nameof(dueTime)); }
            if (period is not { } interval) { return; }
            if (interval <= TimeSpan.Zero || interval > MaximumDelay) { throw new ArgumentOutOfRangeException(nameof(period)); }
            if (options?.Value.MinimumTimerPeriod is { } minPeriod && minPeriod > TimeSpan.Zero && interval < minPeriod)
            {
                throw new ArgumentOutOfRangeException(nameof(period), $"Timer period {interval} is below the configured minimum {minPeriod}.");
            }
        }

        public Task Stop()
        {
            _running = false;
            _failures = 0;
            Context.Timers.Stop(Schedule);
            return Task.CompletedTask;
        }

        protected override async Task OnReminder(string name, CancellationToken cancellationToken)
        {
            if (name != Schedule || !_running || cancellationToken.IsCancellationRequested) { return; }
            if (options?.Value.PauseTimers == true) { return; }
            if (_once) { await Stop().ConfigureAwait(true); }
            try
            {
                await Publish(new TimerTick(Id.FullKey(), Context.Time.GetUtcNow())).ConfigureAwait(true);
                _failures = 0;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                _failures++;
                if (_failures >= MaxConsecutiveFailures) { await Stop().ConfigureAwait(true); }
                throw;
            }
        }
    }
}
