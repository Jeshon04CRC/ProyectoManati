using UnityEngine;

/// <summary>Shared evaluation contract for independent training agents.</summary>
public interface IManateeEvaluationAgent
{
    MSwimMotor Motor { get; }
    int ObservationCount { get; }
    bool ExternalEvaluation { get; }
    bool EvaluationContact { get; }
    void ConfigureEvaluation(Transform target);
    void SetEvaluationRunning(bool running);
    void SetExternalTargetVelocity(Vector3 velocity);
}
