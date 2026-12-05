using System.IO;
using System.Windows.Media.Imaging;
using WinPet.Core;

namespace WinPet;

/// <summary>
/// Central observable store for WinPet profiles, settings, and cached WPF BitmapSource pose packs.
/// </summary>
public sealed class PetStore
{
    public PetStorage Storage { get; }
    public List<PetProfile> Profiles { get; private set; }
    public PetSettings Settings { get; private set; }

    private readonly Dictionary<Guid, BitmapSource> _baseImageCache = [];
    private readonly Dictionary<Guid, Dictionary<PetPose, BitmapSource>> _poseCache = [];

    public event Action? StateChanged;

    public PetStore()
    {
        Storage = new PetStorage();
        Profiles = Storage.LoadProfiles();
        Settings = Storage.LoadSettings();
    }

    public PetProfile SelectedProfile =>
        Profiles.FirstOrDefault(p => p.Id == Settings.SelectedPetId) ?? PetProfile.BuiltInDefault;

    public List<PetProfile> ActiveProfiles
    {
        get
        {
            var ids = Settings.ResolvedActivePetIds;
            var list = ids
                .Select(id => Profiles.FirstOrDefault(p => p.Id == id))
                .Where(p => p is not null)
                .Cast<PetProfile>()
                .ToList();
            return list.Count > 0 ? list : [PetProfile.BuiltInDefault];
        }
    }

    public void SaveSettings()
    {
        Storage.SaveSettings(Settings);
        StateChanged?.Invoke();
    }

    public void SelectPet(Guid id)
    {
        Settings.SelectedPetId = id;
        if (!Settings.ResolvedActivePetIds.Contains(id))
        {
            Settings.ActivePetIds = [id];
        }
        SaveSettings();
    }

    public void ToggleActivePet(Guid id, bool active)
    {
        var ids = new List<Guid>(Settings.ResolvedActivePetIds);
        if (active && !ids.Contains(id))
        {
            ids.Add(id);
        }
        else if (!active && ids.Count > 1)
        {
            ids.Remove(id);
        }
        Settings.ActivePetIds = ids;
        if (!ids.Contains(Settings.SelectedPetId))
        {
            Settings.SelectedPetId = ids[0];
        }
        SaveSettings();
    }

    public PetProfile ImportSpriteSheet(string name, byte[] imageBytes, SpriteSheetLayout layout = SpriteSheetLayout.Grid4x3)
    {
        var sliced = SpriteSheetSlicer.Slice(imageBytes, layout, Settings.AutoRemoveBackground);
        var basePose = sliced.TryGetValue(PetPose.Idle, out var idle)
            ? idle
            : sliced.Values.First();

        var added = Storage.AddPet(name, basePose, Settings.AutoRemoveBackground);
        var withPoses = Storage.SavePosePack(added.Id, sliced);

        Profiles = Storage.LoadProfiles();
        _baseImageCache.Remove(withPoses.Id);
        _poseCache.Remove(withPoses.Id);
        Settings.SelectedPetId = withPoses.Id;
        Settings.ActivePetIds = [withPoses.Id];
        SaveSettings();
        return withPoses;
    }

    public PetProfile ImportArchive(byte[] archiveBytes)
    {
        var imported = PetArchive.ImportData(archiveBytes, Storage);
        Profiles = Storage.LoadProfiles();
        Settings.SelectedPetId = imported.Id;
        Settings.ActivePetIds = [imported.Id];
        SaveSettings();
        return imported;
    }

    public void DeletePet(Guid id)
    {
        Storage.DeletePet(id);
        _baseImageCache.Remove(id);
        _poseCache.Remove(id);
        Profiles = Storage.LoadProfiles();

        var active = Settings.ResolvedActivePetIds.Where(x => x != id).ToList();
        if (active.Count == 0) active.Add(PetProfile.BuiltInDefaultId);
        Settings.ActivePetIds = active;
        if (Settings.SelectedPetId == id) Settings.SelectedPetId = active[0];
        SaveSettings();
    }

    public BitmapSource? GetBaseImage(PetProfile profile)
    {
        if (profile.IsBuiltIn) return null;
        if (_baseImageCache.TryGetValue(profile.Id, out var cached)) return cached;
        var data = Storage.LoadImageData(profile);
        if (data is null) return null;
        var bmp = DecodeBitmap(data);
        if (bmp is not null) _baseImageCache[profile.Id] = bmp;
        return bmp;
    }

    public Dictionary<PetPose, BitmapSource> GetPoseImages(PetProfile profile)
    {
        if (profile.IsBuiltIn || !profile.HasPosePack) return [];
        if (_poseCache.TryGetValue(profile.Id, out var cached)) return cached;

        var dict = new Dictionary<PetPose, BitmapSource>();
        if (profile.PoseFileNames is not null)
        {
            foreach (var pose in profile.PoseFileNames.Keys)
            {
                var bytes = Storage.LoadPoseImageData(profile, pose);
                if (bytes is null) continue;
                var bmp = DecodeBitmap(bytes);
                if (bmp is not null) dict[pose] = bmp;
            }
        }
        _poseCache[profile.Id] = dict;
        return dict;
    }

    private static BitmapSource? DecodeBitmap(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }
}
