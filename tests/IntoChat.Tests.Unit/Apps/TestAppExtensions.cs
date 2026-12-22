using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.UI;

namespace IntoChat.Apps.Tests.Unit;

public sealed class InstalledApp<TApp> where TApp : Neuron
{
    private readonly TestHost _os;
    private readonly IScreen _screen;
    private readonly TApp _app;

    public InstalledApp(TestHost os, IScreen screen, TApp app)
    {
        _os = os;
        _screen = screen;
        _app = app;
    }

    public TestHost OS => _os;

    // The person who uses the installed app's screen (the brain's owner, as the edge stands them), unless the fact already stamped a
    // caller of its own.
    private IDisposable? AsUser() => _os.Edge.Current is null
        ? _os.Edge.Enter(IntoChat.Testing.TestCallers.Stand(_os.Edge.Person("local", "local", new BrainId("local")), IntoChat.Access.Standing.Owner))
        : null;

    public TApp App => _app;
    public IScreen Screen => _screen;

    public PresentedView Main
    {
        get
        {
            using var user = AsUser();
            var published = _screen.Read().GetAwaiter().GetResult();
            return published is not null ? PresentedView.From(published) : new PresentedView("main", null);
        }
    }

    public PresentedView Side
    {
        get
        {
            if (_app is IntoChat.Apps.Tasks.TasksApp tasks)
            {
                return new PresentedView("side", tasks.RenderSide());
            }
            using var user = AsUser();
            var published = _screen.Read().GetAwaiter().GetResult();
            return published is not null ? PresentedView.From(published) : new PresentedView("side", null);
        }
    }

    private static string ResolveSignalAlias(Type appType, string operation)
    {
        foreach (var method in appType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (method.GetCustomAttribute<OnAttribute>() is null)
            {
                continue;
            }
            var paramType = method.GetParameters().FirstOrDefault()?.ParameterType;
            if (paramType is null || !typeof(Signal).IsAssignableFrom(paramType))
            {
                continue;
            }

            var alias = paramType.GetCustomAttribute<SignalAttribute>()?.Alias ?? paramType.Name;
            if (string.Equals(method.Name, operation, StringComparison.OrdinalIgnoreCase)
                || string.Equals(alias, operation, StringComparison.OrdinalIgnoreCase)
                || alias.EndsWith("." + operation, StringComparison.OrdinalIgnoreCase))
            {
                return alias;
            }
        }
        return operation;
    }

    public async Task Request(string operation, object? input = null)
    {
        var inputType = input?.GetType();
        var signalAlias = inputType?.GetCustomAttribute<SignalAttribute>()?.Alias
            ?? ResolveSignalAlias(typeof(TApp), operation);
        var json = input is not null
            ? JsonSerializer.SerializeToElement(input, RuntimeProtocol.OptionsFor(inputType!))
            : (JsonElement?)null;
        using (AsUser()) { await _screen.Request(signalAlias, json); }
        await _os.Idle();
    }
}

public static class TestOsAppExtensions
{
    public static async Task<InstalledApp<TApp>> Install<TApp>(this TestHost os) where TApp : Neuron, IScreen
    {
        os.Register<TApp>();
        // An app's views slot the shipped control neurons (the product registers them with the app assembly).
        os.Register<IntoChat.Modules.UI.Controls.ToggleSwitchNeuron>().Register<IntoChat.Modules.UI.Controls.ComboBoxNeuron>().Register<IntoChat.Modules.UI.Controls.FormNeuron>()
            .Register<IntoChat.Modules.UI.Controls.ChatThreadNeuron>().Register<IntoChat.Modules.UI.Controls.TabStripNeuron>()
            .Register<IntoChat.Modules.UI.Controls.SliderNeuron>().Register<IntoChat.Modules.UI.Controls.QueryTableNeuron>()
            .Register<IntoChat.Modules.UI.Controls.CheckBoxNeuron>().Register<IntoChat.Modules.UI.Controls.ButtonNeuron>()
            .Register<IntoChat.Modules.UI.Controls.ListBoxNeuron>().Register<IntoChat.Modules.UI.Controls.SearchBoxNeuron>();
        var alias = PlainNeuronContracts.TypeOf(typeof(TApp))
            ?? typeof(TApp).GetCustomAttribute<NeuronAttribute>()?.Type
            ?? typeof(TApp).Name;
        var id = new NeuronId(new BrainId("local"), alias, "default");
        TApp? app = null;
        using (IntoChat.Neurons.NeuronActivationScope.Capture(neuron =>
        {
            if (neuron is TApp typed)
            {
                app = typed;
            }
        }))
        {
            await os.Activate(id);
        }
        await os.Idle();
        var screen = os.Get<IScreen>(id);
        if (app is null)
        {
            throw new InvalidOperationException($"App instance was not captured during activation of {id}.");
        }

        return new InstalledApp<TApp>(os, screen, app);
    }
}
