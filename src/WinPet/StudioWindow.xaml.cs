using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinPet.Core;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfClipboard = System.Windows.Clipboard;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace WinPet;

public partial class StudioWindow : Window
{
    private readonly PetStore _store;
    private readonly Action<PetToyKind> _spawnToy;
    private bool _isLoading;

    public StudioWindow(PetStore store, Action<PetToyKind> spawnToy)
    {
        InitializeComponent();
        _store = store;
        _spawnToy = spawnToy;
        _store.StateChanged += RefreshUi;
        RefreshUi();
    }

    protected override void OnClosed(EventArgs e)
    {
        _store.StateChanged -= RefreshUi;
        base.OnClosed(e);
    }

    private void RefreshUi()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshUi);
            return;
        }

        _isLoading = true;
        try
        {
            var s = _store.Settings;
            LivingModeCheck.IsChecked = s.IsAutonomousLivingEnabled;
            VisibleCheck.IsChecked = s.IsVisible;
            PerchCheck.IsChecked = s.IsPerchOnWindowsEnabled;
            ParticlesCheck.IsChecked = s.ShowParticles;
            StartupCheck.IsChecked = Win32WindowDetector.IsLaunchAtLoginEnabled();

            PetSizeSlider.Value = s.PetSize;
            PetSizeLabel.Text = $"{(int)Math.Round(s.PetSize)} px";
            SpeedSlider.Value = s.MovementSpeed;
            SpeedLabel.Text = $"{(int)Math.Round(s.MovementSpeed)} px/s";

            ModeCombo.SelectedIndex = s.BehaviorMode switch
            {
                PetBehaviorMode.Roam => 0,
                PetBehaviorMode.FollowMouse => 1,
                PetBehaviorMode.StayPut => 2,
                _ => 0
            };

            RebuildPetList();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void RebuildPetList()
    {
        PetListPanel.Children.Clear();
        var activeIds = _store.Settings.ResolvedActivePetIds;

        foreach (var profile in _store.Profiles)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var activeBox = new WpfCheckBox
            {
                Content = profile.HasPosePack ? $"{profile.Name} (12 Poses)" : profile.Name,
                IsChecked = activeIds.Contains(profile.Id),
                FontWeight = profile.Id == _store.Settings.SelectedPetId ? FontWeights.Bold : FontWeights.Normal
            };
            var id = profile.Id;
            activeBox.Click += (_, _) => _store.ToggleActivePet(id, activeBox.IsChecked == true);
            DockPanel.SetDock(activeBox, Dock.Left);
            row.Children.Add(activeBox);

            var right = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            DockPanel.SetDock(right, Dock.Right);

            var selectBtn = new System.Windows.Controls.Button { Content = "Select", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
            selectBtn.Click += (_, _) => _store.SelectPet(id);
            right.Children.Add(selectBtn);

            if (!profile.IsBuiltIn)
            {
                var delBtn = new System.Windows.Controls.Button { Content = "Delete", Padding = new Thickness(10, 4, 10, 4) };
                delBtn.Click += (_, _) => _store.DeletePet(id);
                right.Children.Add(delBtn);
            }

            row.Children.Add(right);
            PetListPanel.Children.Add(row);
        }
    }

    private SpriteStyle SelectedStyle() => StyleCombo.SelectedIndex switch
    {
        1 => SpriteStyle.ThreeDCharacter,
        2 => SpriteStyle.PixelArt,
        _ => SpriteStyle.Photorealistic
    };

    private void CopyPrompt_Click(object sender, RoutedEventArgs e)
    {
        var prompt = SpriteSheetPromptBuilder.BuildPrompt(SelectedStyle(), SpriteSheetLayout.Grid4x3);
        WpfClipboard.SetText(prompt);
        StatusText.Text = "✅ 12-pose 4×3 prompt copied! Paste it with your pet photo in Gemini, ChatGPT, or Claude.";
    }

    private void OpenGemini_Click(object sender, RoutedEventArgs e) => OpenUrl("https://gemini.google.com/app");
    private void OpenChatGpt_Click(object sender, RoutedEventArgs e) => OpenUrl("https://chatgpt.com/");
    private void OpenClaude_Click(object sender, RoutedEventArgs e) => OpenUrl("https://claude.ai/");

    private static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void ImportSpriteSheet_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new WpfOpenFileDialog
        {
            Title = "Select 4×3 Sprite Sheet Image",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp"
        };
        if (dlg.ShowDialog() == true)
        {
            ImportSpriteFile(dlg.FileName);
        }
    }

    private void Window_DragOver(object sender, WpfDragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            var file = files[0];
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is ".winpet" or ".macpet")
            {
                ImportArchiveFile(file);
            }
            else
            {
                ImportSpriteFile(file);
            }
        }
    }

    private void ImportSpriteFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var name = string.IsNullOrWhiteSpace(PetNameBox.Text) ? Path.GetFileNameWithoutExtension(path) : PetNameBox.Text.Trim();
            var profile = _store.ImportSpriteSheet(name, bytes, SpriteSheetLayout.Grid4x3);
            StatusText.Text = $"🎉 Imported \"{profile.Name}\" with 12 animated poses!";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"⚠️ Could not slice image: {ex.Message}";
        }
    }

    private void ImportArchive_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new WpfOpenFileDialog
        {
            Title = "Import .winpet or .macpet Archive",
            Filter = "Pet Archives (*.winpet;*.macpet)|*.winpet;*.macpet|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            ImportArchiveFile(dlg.FileName);
        }
    }

    private void ImportArchiveFile(string path)
    {
        try
        {
            var imported = _store.ImportArchive(File.ReadAllBytes(path));
            StatusText.Text = $"🎉 Imported archive \"{imported.Name}\"!";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"⚠️ Invalid archive: {ex.Message}";
        }
    }

    private void ExportArchive_Click(object sender, RoutedEventArgs e)
    {
        var selected = _store.SelectedProfile;
        if (selected.IsBuiltIn)
        {
            StatusText.Text = "Select a custom pet first to export as a .winpet archive.";
            return;
        }

        var dlg = new WpfSaveFileDialog
        {
            Title = "Export Pet Archive",
            FileName = $"{selected.Name}.winpet",
            Filter = "WinPet Archive (*.winpet)|*.winpet"
        };
        if (dlg.ShowDialog() == true)
        {
            var data = PetArchive.ExportData(selected, _store.Storage);
            File.WriteAllBytes(dlg.FileName, data);
            StatusText.Text = $"✅ Exported \"{selected.Name}\" to {Path.GetFileName(dlg.FileName)}.";
        }
    }

    private void ThrowBall_Click(object sender, RoutedEventArgs e) => _spawnToy(PetToyKind.Ball);
    private void DropTreat_Click(object sender, RoutedEventArgs e) => _spawnToy(PetToyKind.Treat);

    private void LivingModeCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _store.Settings.IsAutonomousLivingEnabled = LivingModeCheck.IsChecked == true;
        _store.SaveSettings();
    }

    private void VisibleCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _store.Settings.IsVisible = VisibleCheck.IsChecked == true;
        _store.SaveSettings();
    }

    private void PerchCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _store.Settings.IsPerchOnWindowsEnabled = PerchCheck.IsChecked == true;
        _store.SaveSettings();
    }

    private void ParticlesCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _store.Settings.ShowParticles = ParticlesCheck.IsChecked == true;
        _store.SaveSettings();
    }

    private void StartupCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        Win32WindowDetector.SetLaunchAtLogin(StartupCheck.IsChecked == true);
    }

    private void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || ModeCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<PetBehaviorMode>(item.Tag?.ToString(), out var mode))
        {
            _store.Settings.BehaviorMode = mode;
            _store.SaveSettings();
        }
    }

    private void PetSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading) return;
        _store.Settings.PetSize = e.NewValue;
        PetSizeLabel.Text = $"{(int)Math.Round(e.NewValue)} px";
        _store.SaveSettings();
    }

    private void SpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading) return;
        _store.Settings.MovementSpeed = e.NewValue;
        SpeedLabel.Text = $"{(int)Math.Round(e.NewValue)} px/s";
        _store.SaveSettings();
    }
}
