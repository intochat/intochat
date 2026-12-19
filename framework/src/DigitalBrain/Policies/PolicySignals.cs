namespace DigitalBrain.Limits;

[Signal("policy.proposed")]
public sealed record PolicyProposed(string RuleId, string PlanId, string Text) : Signal;

[Signal("policy.adopted")]
public sealed record PolicyAdopted(string RuleId, string Action, string Text) : Signal;

[Signal("policy.refused")]
public sealed record PolicyRefused(string Action, decimal Amount, string RuleId) : Signal;

[Signal("policy.retired")]
public sealed record PolicyRetired(string RuleId) : Signal;
