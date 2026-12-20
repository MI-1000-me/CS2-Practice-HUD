namespace PracticeHud.Core;

// Sampled only on weapon_fire. A missing value does not imply perfect accuracy.
public sealed record WeaponTelemetry(int Mode, float MaxSpeed, float? Move, float? Stand,
    float? Crouch, float? CycleSeconds, float? Penalty, float? RecoveryStand, float? RecoveryCrouch,
    float? RecoilIndex);
