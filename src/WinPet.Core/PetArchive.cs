using System.Text.Json;

namespace WinPet.Core;

/// <summary>
/// Shareable .winpet / .macpet archive export & import preserving all 12 poses.
/// </summary>
public static class PetArchive
{
    private sealed class ArchivePayload
    {
        public int Version { get; set; } = 1;
        public string Name { get; set; } = "My Pet";
        public bool BackgroundRemoved { get; set; } = true;
        public string BaseImageBase64 { get; set; } = string.Empty;
        public Dictionary<string, string>? PosesBase64 { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static byte[] ExportData(PetProfile profile, PetStorage storage)
    {
        if (profile.IsBuiltIn)
        {
            throw new InvalidOperationException("Built-in default pet cannot be exported.");
        }

        var baseBytes = storage.LoadImageData(profile)
            ?? throw new InvalidOperationException("Pet base image not found.");

        var poses = new Dictionary<string, string>();
        if (profile.PoseFileNames is not null)
        {
            foreach (var pose in profile.PoseFileNames.Keys)
            {
                var data = storage.LoadPoseImageData(profile, pose);
                if (data is { Length: > 0 })
                {
                    poses[pose.ToString()] = Convert.ToBase64String(data);
                }
            }
        }

        var payload = new ArchivePayload
        {
            Version = 1,
            Name = profile.Name,
            BackgroundRemoved = profile.BackgroundRemoved,
            BaseImageBase64 = Convert.ToBase64String(baseBytes),
            PosesBase64 = poses.Count > 0 ? poses : null
        };

        return JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
    }

    public static PetProfile ImportData(byte[] archiveBytes, PetStorage storage)
    {
        ArchivePayload payload;
        try
        {
            payload = JsonSerializer.Deserialize<ArchivePayload>(archiveBytes, JsonOptions)
                ?? throw new InvalidDataException("Empty archive payload.");
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Invalid .winpet / .macpet archive data.", ex);
        }

        if (string.IsNullOrWhiteSpace(payload.BaseImageBase64))
        {
            throw new InvalidDataException("Archive is missing base image data.");
        }

        var baseBytes = Convert.FromBase64String(payload.BaseImageBase64);
        var added = storage.AddPet(payload.Name, baseBytes, payload.BackgroundRemoved);

        if (payload.PosesBase64 is { Count: > 0 })
        {
            var poseDict = new Dictionary<PetPose, byte[]>();
            foreach (var (key, b64) in payload.PosesBase64)
            {
                if (Enum.TryParse<PetPose>(key, ignoreCase: true, out var pose))
                {
                    poseDict[pose] = Convert.FromBase64String(b64);
                }
            }
            if (poseDict.Count > 0)
            {
                added = storage.SavePosePack(added.Id, poseDict);
            }
        }

        return added;
    }
}
