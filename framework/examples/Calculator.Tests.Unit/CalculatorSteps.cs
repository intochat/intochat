using DigitalBrain;
using DigitalBrain.Examples.Calculator;
using DigitalBrain.Testing.Bdd;
using Reqnroll;

namespace Calculator.Tests.Unit;

[Binding]
public sealed class CalculatorSteps
{
    private static readonly BrainId CalculatorBrain = new("test");
    private readonly TestOsBddContext _context;

    public CalculatorSteps(TestOsBddContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    [Given(@"the Calculator screen is open")]
    public async Task GivenTheCalculatorScreenIsOpen()
    {
        EnsureCalculatorInitialized();
        using (EnterPerson())
        {
            _ = await _context.OpenScreenAsync("app.calculator", "default", CalculatorBrain).ConfigureAwait(false);
        }
    }

    [When(@"I press ""(.*)""")]
    public async Task WhenIPress(string key)
    {
        EnsureCalculatorInitialized();
        using (EnterPerson())
        {
            var session = await EnsureSessionAsync().ConfigureAwait(false);
            await session.RequestAsync(new CalculatorPress(key)).ConfigureAwait(false);
        }
        await _context.IdleAsync().ConfigureAwait(false);
    }

    [When(@"I clear the calculator")]
    public async Task WhenIClearTheCalculator()
    {
        EnsureCalculatorInitialized();
        using (EnterPerson())
        {
            var session = await EnsureSessionAsync().ConfigureAwait(false);
            await session.RequestAsync(new CalculatorClear()).ConfigureAwait(false);
        }
        await _context.IdleAsync().ConfigureAwait(false);
    }

    [Then(@"the calculator display should show ""(.*)""")]
    public async Task ThenTheCalculatorDisplayShouldShow(string expectedDisplay)
    {
        EnsureCalculatorInitialized();
        using (EnterPerson())
        {
            var session = await EnsureSessionAsync().ConfigureAwait(false);
            _ = await session.RefreshAsync().ConfigureAwait(false);
            session.ShouldDisplayText(expectedDisplay);
        }
    }

    [Then(@"the last operation was rejected with ""(.*)""")]
    public void ThenTheLastOperationWasRejectedWith(string expectedMessage)
    {
        Assert.Contains(
            _context.Os.Failures,
            failure => failure.Message.Contains(expectedMessage, StringComparison.Ordinal));
    }

    private IDisposable EnterPerson()
        => _context.Os.Edge.Enter(_context.Os.Edge.Person("person", "person-account", CalculatorBrain));

    private void EnsureCalculatorInitialized()
    {
        _ = _context.EnsureInitialized("calculator-screen", os =>
        {
            os.Register(typeof(CalculatorScreen).Assembly);
            var scope = os.Edge.Enter(os.Edge.Person("person", "person-account", CalculatorBrain));
            _context.TrackDisposable(scope);
        });
    }

    private Task<BddScreenSession> EnsureSessionAsync()
        => _context.ActiveScreen is { } active
            ? Task.FromResult(active)
            : _context.OpenScreenAsync("app.calculator", "default", CalculatorBrain);
}
