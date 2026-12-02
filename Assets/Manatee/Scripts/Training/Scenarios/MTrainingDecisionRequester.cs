using Unity.MLAgents;

/// <summary>
/// Decision requester that stops asking the policy for decisions and actions while a rule-driven activity
/// (feeding, grazing, rest) or the breathing animation owns the body.
/// </summary>
public sealed class MTrainingDecisionRequester : DecisionRequester
{
    /// <summary>True while the agent's policy is paused.</summary>
    bool ActivityInProgress => Agent is ManateeLocomotionAgentBase swimmer && swimmer.PolicyPaused;

    /// <summary>Skips decisions while an activity is in progress.</summary>
    protected override bool ShouldRequestDecision(DecisionRequestContext context) =>
        !ActivityInProgress && base.ShouldRequestDecision(context);

    /// <summary>Skips actions while an activity is in progress.</summary>
    protected override bool ShouldRequestAction(DecisionRequestContext context) =>
        !ActivityInProgress && base.ShouldRequestAction(context);
}
