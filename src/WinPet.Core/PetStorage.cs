using System.Text.Json;

namespace WinPet.Core;

/// <summary>
/// Local JSON + pose PNG persistence under %LOCALAPPDATA%\WinPet (100% offline).
/// </summary>
public sealed class PetStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string BaseDirectory { get; }
    private string PetsDirectory => Path.Combine(BaseDirectory, "pets");
    private string ProfilesPath => Path.Combine(BaseDirectory, "profiles.json");
    private string SettingsPath => Path.Combine(BaseDirectory, "settings.json");

    public PetStorage(string? baseDirectory = null)
    {
        BaseDirectory = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinPet");
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(PetsDirectory);
    }

    public List<PetProfile> LoadProfiles()
    {
        var result = new List<PetProfile> { PetProfile.BuiltInDefault };
        if (!File.Exists(ProfilesPath)) return result;

        try
        {
            var json = File.ReadAllText(ProfilesPath);
            var stored = JsonSerializer.Deserialize<List<PetProfile>>(json, JsonOptions);
            if (stored is not null)
            {
                foreach (var p in stored)
                {
                    if (p.Id != PetProfile.BuiltInDefaultId)
                    {
                        result.Add(p);
                    }
                }
            }
        }
        catch
        {
            // Recover gracefully from corrupted JSON
        }

        return result;
    }

    public PetSettings LoadSettings()
    {
        if (!File.Exists(SettingsPath))
        {
            var fresh = new PetSettings();
            fresh.Sanitize();
            return fresh;
        }

        try
        {
            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<PetSettings>(json, JsonOptions) ?? new PetSettings();
            settings.Sanitize();
            return settings;
        }
        catch
        {
            var fresh = new PetSettings();
            fresh.Sanitize();
            return fresh;
        }
    }

    public void SaveSettings(PetSettings settings)
    {
        settings.Sanitize();
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public PetProfile AddPet(string name, byte[] pngData, bool backgroundRemoved = true)
    {
        if (pngData is null || pngData.Length == 0)
        {
            throw new ArgumentException("PNG data cannot be empty.", nameof(pngData));
        }

        var id = Guid.NewGuid();
        var fileName = $"{id:N}.png";
        Directory.CreateDirectory(PetsDirectory);
        File.WriteAllBytes(Path.Combine(PetsDirectory, fileName), pngData);

        var profile = new PetProfile
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? "My Pet" : name.Trim(),
            ImageFileName = fileName,
            CreatedAtUtc = DateTime.UtcNow,
            BackgroundRemoved = backgroundRemoved,
            IsBuiltIn = false
        };

        var all = LoadProfiles().Where(p => !p.IsBuiltIn).ToList();
        all.Add(profile);
        SaveProfiles(all);
        return profile;
    }

    public PetProfile SavePosePack(Guid petId, Dictionary<PetPose, byte[]> poses)
    {
        var custom = LoadProfiles().Where(p => !p.IsBuiltIn).ToList();
        var idx = custom.FindIndex(p => p.Id == petId);
        if (idx < 0)
        {
            throw new InvalidOperationException($"Pet {petId} not found.");
        }

        Directory.CreateDirectory(PetsDirectory);
        var poseFileNames = new Dictionary<PetPose, string>();
        foreach (var (pose, bytes) in poses)
        {
            var fileName = $"{petId:N}_{pose}.png";
            File.WriteAllBytes(Path.Combine(PetsDirectory, fileName), bytes);
            poseFileNames[pose] = fileName;
        }

        var updated = custom[idx] with { PoseFileNames = poseFileNames };
        custom[idx] = updated;
        SaveProfiles(custom);
        return updated;
    }

    public void DeletePet(Guid petId)
    {
        if (petId == PetProfile.BuiltInDefaultId)
        {
            throw new InvalidOperationException("Cannot delete the built-in default pet.");
        }

        var custom = LoadProfiles().Where(p => !p.IsBuiltIn).ToList();
        var target = custom.FirstOrDefault(p => p.Id == petId);
        if (target is null) return;

        if (target.ImageFileName is not null)
        {
            TryDeleteFile(Path.Combine(PetsDirectory, target.ImageFileName));
        }
        if (target.PoseFileNames is not null)
        {
            foreach (var file in target.PoseFileNames.Values)
            {
                TryDeleteFile(Path.Combine(PetsDirectory, file));
            }
        }

        custom.RemoveAll(p => p.Id == petId);
        SaveProfiles(custom);
    }

    public byte[]? LoadImageData(PetProfile profile)
    {
        if (profile.ImageFileName is null) return null;
        var path = Path.Combine(PetsDirectory, profile.ImageFileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public byte[]? LoadPoseImageData(PetProfile profile, PetPose pose)
    {
        if (profile.PoseFileNames is null || !profile.PoseFileNames.TryGetValue(pose, out var file))
        {
            return null;
        }
        var path = Path.Combine(PetsDirectory, file);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private void SaveProfiles(List<PetProfile> customProfiles)
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(ProfilesPath, JsonSerializer.Serialize(customProfiles, JsonOptions));
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore locked files
        }
    }
}
