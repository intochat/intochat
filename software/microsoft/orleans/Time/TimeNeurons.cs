using Orleans.Concurrency;
using ITimer = Microsoft.Software.Orleans.Contracts.ITimer;
using Microsoft.Software.Orleans.Contracts;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;

namespace Microsoft.Software.Orleans.Time
{
    [GrainType("reminder")]
    internal sealed class ReminderNeuron : Neuron, IReminder, IRemindable
    {
        private const string Name = "tick";
        private const string RetiredJob = "job";

        public async Task Start(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime < TimeSpan.Zero || dueTime > TimerNeuron.MaximumDelay) { throw new ArgumentOutOfRangeException(nameof(dueTime)); }
            if (period <= TimeSpan.Zero || period > TimerNeuron.MaximumDelay) { throw new ArgumentOutOfRangeException(nameof(period)); }

            if (GrainContext is not null)
            {
                _ = await this.RegisterOrUpdateReminder(Name, dueTime, period).ConfigureAwait(true);
            }
        }

        public async Task Stop()
        {
            if (GrainContext is not null)
            {
                if (await this.GetReminder(Name).ConfigureAwait(true) is { } reminder)
                {
                    await this.UnregisterReminder(reminder).ConfigureAwait(true);
                }
            }
        }

        public async Task ReceiveReminder(string reminderName, TickStatus status)
        {
            if (reminderName == Name)
            {
                await Emit(new ReminderTick(Id, Clock.GetUtcNow()));
            }
            else if (reminderName == RetiredJob && GrainContext is not null)
            {
                if (await this.GetReminder(reminderName).ConfigureAwait(true) is { } retired)
                {
                    await this.UnregisterReminder(retired).ConfigureAwait(true);
                }
            }
        }
    }
}

namespace Microsoft.Software.Orleans.Time
{
    [GrainType("timer")]
    internal sealed class TimerNeuron(IOptions<TimeModuleOptions>? options = null) : Neuron, ITimer
    {
        internal const int MaxConsecutiveFailures = 3;
        internal static readonly TimeSpan MaximumDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        internal static readonly TimeSpan DefaultMinimumProductionPeriod = TimeSpan.FromSeconds(1);
        private IGrainTimer? _grainTimer;
        private bool _running;
        private bool _once;
        private int _failures;

        public Task Start(TimeSpan dueTime, TimeSpan? period = null)
        {
            ValidateDelay(dueTime, period);
            _grainTimer?.Dispose();
            _grainTimer = null;
            _running = true;
            _once = period is null;
            _failures = 0;

            if (GrainContext is not null)
            {
                var interval = period ?? Timeout.InfiniteTimeSpan;
                _grainTimer = this.RegisterGrainTimer(
                    static (self, ct) => self.OnTickAsync(ct),
                    this,
                    new GrainTimerCreationOptions
                    {
                        DueTime = dueTime,
                        Period = interval,
                        Interleave = false,
                        KeepAlive = false,
                    });
            }

            return Task.CompletedTask;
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
            _grainTimer?.Dispose();
            _grainTimer = null;
            return Task.CompletedTask;
        }

        private async Task OnTickAsync(CancellationToken cancellationToken)
        {
            if (!_running || cancellationToken.IsCancellationRequested) { return; }
            if (options?.Value.PauseTimers == true) { return; }
            if (_once) { await Stop().ConfigureAwait(true); }
            try
            {
                await Emit(new TimerTick(Id.FullKey(), Clock.GetUtcNow()), cancellationToken);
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
