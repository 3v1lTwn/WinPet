using System.Text.Json.Serialization;

namespace WinPet.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PetPose
{
    Idle,
    IdleAlert,
    Walk1,
    Walk2,
    Walk3,
    Walk4,
    Run1,
    Run2,
    Jump,
    Happy,
    Eating,
    Sleeping
}

public sealed record PetProfile
{
    public static readonly Guid BuiltInDefaultId = new("00000000-0000-0000-0000-000000000001");

    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "My Pet";
    public string? ImageFileName { get; init; }
    public Dictionary<PetPose, string>? PoseFileNames { get; init; }
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public bool BackgroundRemoved { get; init; } = true;
    public bool IsBuiltIn { get; init; }

    [JsonIgnore]
    public bool HasPosePack => PoseFileNames is { Count: > 0 };

    public static PetProfile BuiltInDefault => new()
    {
        Id = BuiltInDefaultId,
        Name = "Mochi (Default Cat)",
        ImageFileName = null,
        PoseFileNames = null,
        CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        BackgroundRemoved = true,
        IsBuiltIn = true
    };
}
