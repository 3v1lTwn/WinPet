using System.Text.Json.Serialization;

namespace WinPet.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PetBehaviorMode
{
    Roam,
    FollowMouse,
    StayPut
}

public sealed class PetSettings
{
    public const double MinPetSize = 64;
    public const double MaxPetSize = 280;
    public const double MinSpeed = 30;
    public const double MaxSpeed = 300;

    public Guid SelectedPetId { get; set; } = PetProfile.BuiltInDefaultId;
    public List<Guid>? ActivePetIds { get; set; }
    /// <summary>Rendered square dimension of the pet in DIPs (default 140, clamped 64..280).</summary>
    public double PetSize { get; set; } = 140;
    /// <summary>Base horizontal walking speed in DIPs/second (default 150, clamped 30..300).</summary>
    public double MovementSpeed { get; set; } = 150;
    public PetBehaviorMode BehaviorMode { get; set; } = PetBehaviorMode.Roam;
    public bool AutoRemoveBackground { get; set; } = true;
    public bool ShowParticles { get; set; } = true;
    public bool IsVisible { get; set; } = true;
    public bool? PerchOnWindows { get; set; } = true;
    public bool? AutonomousLivingMode { get; set; } = true;

    [JsonIgnore]
    public List<Guid> ResolvedActivePetIds =>
        ActivePetIds is { Count: > 0 } ? ActivePetIds : [SelectedPetId];

    [JsonIgnore]
    public bool IsPerchOnWindowsEnabled
    {
        get => PerchOnWindows ?? true;
        set => PerchOnWindows = value;
    }

    [JsonIgnore]
    public bool IsAutonomousLivingEnabled
    {
        get => AutonomousLivingMode ?? true;
        set => AutonomousLivingMode = value;
    }

    public void Sanitize()
    {
        PetSize = Clamp(PetSize, MinPetSize, MaxPetSize);
        MovementSpeed = Clamp(MovementSpeed, MinSpeed, MaxSpeed);
        if (ActivePetIds is null || ActivePetIds.Count == 0)
        {
            ActivePetIds = [SelectedPetId];
        }
        PerchOnWindows ??= true;
        AutonomousLivingMode ??= true;
    }

    private static double Clamp(double value, double min, double max) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : min;
}
