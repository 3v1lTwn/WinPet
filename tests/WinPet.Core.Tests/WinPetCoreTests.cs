using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using WinPet.Core;
using Xunit;

namespace WinPet.Core.Tests;

public sealed class WinPetCoreTests
{
    private static readonly Rect2D Bounds = new(0, 0, 1200, 800);

    [Fact]
    public void DefaultSettingsUse140PxAnd150Speed()
    {
        var settings = new PetSettings();
        settings.Sanitize();

        Assert.Equal(140, settings.PetSize);
        Assert.Equal(150, settings.MovementSpeed);
        Assert.True(settings.IsPerchOnWindowsEnabled);
        Assert.True(settings.IsAutonomousLivingEnabled);
        Assert.Equal([PetProfile.BuiltInDefaultId], settings.ResolvedActivePetIds);
    }

    [Fact]
    public void PetLandsOnWindowPerchAndDropsWhenClosed()
    {
        var engine = new PetBehaviorEngine(Bounds, petSize: 100, behaviorMode: PetBehaviorMode.Roam);
        var window = new Rect2D(300, 120, 500, 280); // MaxY = 400
        engine.PerchOnWindows = true;
        engine.PerchSurfaces = [window];

        engine.SetPosition(new Point2D(500, 480));
        engine.BeginDrag();
        engine.EndDrag();
        Assert.Equal(PetState.Falling, engine.State);

        var landed = false;
        for (var i = 0; i < 80; i++)
        {
            if (engine.Step(1.0 / 60.0).Contains(PetInteractionEvent.Landed))
            {
                landed = true;
                break;
            }
        }

        Assert.True(landed);
        Assert.InRange(engine.Position.Y, 399, 401);

        engine.PerchSurfaces = [];
        engine.Step(1.0 / 60.0);
        Assert.Equal(PetState.Falling, engine.State);
    }

    [Fact]
    public void PetJumpsToFloatingWindowCornerBeforeClimbing()
    {
        var engine = new PetBehaviorEngine(Bounds, petSize: 100, behaviorMode: PetBehaviorMode.Roam, movementSpeed: 150);
        var floatingWindow = new Rect2D(300, 180, 520, 280); // MinY = 180, MaxY = 460
        engine.PerchOnWindows = true;
        engine.PerchSurfaces = [floatingWindow];
        engine.SetPosition(new Point2D(120, 0));

        var ballOnWindow = new Point2D(520, 470);
        var jumpedBeforeClimb = false;
        var climbedBelowWindow = false;
        double? firstClimbY = null;
        var caught = false;

        for (var i = 0; i < 420; i++)
        {
            var events = engine.Step(1.0 / 60.0, toyLocation: ballOnWindow, toyKind: PetToyKind.Ball);
            if (engine.State == PetState.Falling && engine.Velocity.Dy > 0 && firstClimbY is null)
            {
                jumpedBeforeClimb = true;
            }
            if (engine.State == PetState.Climbing)
            {
                firstClimbY ??= engine.Position.Y;
                if (engine.Position.Y < floatingWindow.MinY - 4)
                {
                    climbedBelowWindow = true;
                }
            }
            if (events.Contains(PetInteractionEvent.CaughtToy))
            {
                caught = true;
                break;
            }
        }

        Assert.True(jumpedBeforeClimb);
        Assert.False(climbedBelowWindow);
        Assert.True((firstClimbY ?? 0) >= floatingWindow.MinY - 1);
        Assert.True(caught);
        Assert.True(engine.Position.Y >= floatingWindow.MaxY - 5);
    }

    [Fact]
    public void PerchedPetDropsDownToEatTreatBelow()
    {
        var engine = new PetBehaviorEngine(Bounds, petSize: 100, behaviorMode: PetBehaviorMode.Roam, movementSpeed: 160);
        var window = new Rect2D(200, 100, 600, 300);
        engine.PerchOnWindows = true;
        engine.PerchSurfaces = [window];
        engine.SetPosition(new Point2D(450, 400));

        var treat = new Point2D(500, 20);
        var ate = false;
        for (var i = 0; i < 240; i++)
        {
            if (engine.Step(1.0 / 60.0, toyLocation: treat, toyKind: PetToyKind.Treat).Contains(PetInteractionEvent.AteTreat))
            {
                ate = true;
                break;
            }
        }

        Assert.True(ate);
        Assert.True(engine.Position.Y <= Bounds.MinY + 2);
    }

    [Fact]
    public void ToyEngineCapsRallyAtFourBatsAndConsumesTreat()
    {
        var ball = new PetToyEngine(PetToyKind.Ball, new Point2D(400, 200), new Vector2D(120, 0), Bounds);
        for (var i = 0; i < 4; i++)
        {
            for (var s = 0; s < 5; s++) ball.Step(0.1);
            ball.HandlePetCatch(PetFacing.Right);
        }
        Assert.False(ball.IsActive);

        var treat = new PetToyEngine(PetToyKind.Treat, new Point2D(400, 0), Vector2D.Zero, Bounds);
        treat.HandlePetCatch(PetFacing.Left);
        Assert.False(treat.IsActive);
    }

    [Fact]
    public void PettingDetectorTriggersOnBackAndForthRubbing()
    {
        var detector = new PettingDetector();
        var triggered = false;
        double t = 0;
        double[] xs = [100, 130, 160, 130, 100, 130, 160];
        foreach (var x in xs)
        {
            t += 0.04;
            if (detector.RecordPoint(new Point2D(x, 100), t))
            {
                triggered = true;
                break;
            }
        }
        Assert.True(triggered);
    }

    [Fact]
    public void SpriteSheetSlicerSlices4x3AndRemovesWhiteBackground()
    {
        using var sheet = new Image<Rgba32>(400, 300, new Rgba32(255, 255, 255, 255));
        // Paint a colored pet silhouette in the center of each of the 12 cells
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 4; col++)
            {
                var cx = col * 100 + 50;
                var cy = row * 100 + 50;
                for (var y = cy - 20; y <= cy + 20; y++)
                {
                    for (var x = cx - 22; x <= cx + 22; x++)
                    {
                        sheet[x, y] = new Rgba32(220, 130, 60, 255);
                    }
                }
            }
        }

        using var ms = new MemoryStream();
        sheet.SaveAsPng(ms);
        var sliced = SpriteSheetSlicer.Slice(ms.ToArray(), SpriteSheetLayout.Grid4x3, removeBackground: true, outputDimension: 128);

        Assert.Equal(12, sliced.Count);
        using var idleImg = Image.Load<Rgba32>(sliced[PetPose.Idle]);
        Assert.Equal(128, idleImg.Width);
        Assert.Equal(128, idleImg.Height);
        // Top-left corner must be transparent after white background removal
        Assert.Equal(0, idleImg[0, 0].A);
        // Center pet pixel must remain opaque
        Assert.True(idleImg[64, 64].A > 200);
    }

    [Fact]
    public void PetArchiveRoundTripsAll12Poses()
    {
        var dirA = Path.Combine(Path.GetTempPath(), $"WinPetA-{Guid.NewGuid():N}");
        var dirB = Path.Combine(Path.GetTempPath(), $"WinPetB-{Guid.NewGuid():N}");
        try
        {
            var storageA = new PetStorage(dirA);
            var storageB = new PetStorage(dirB);
            var baseData = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x01 };
            var poses = Enum.GetValues<PetPose>().ToDictionary(p => p, p => new byte[] { 0x89, 0x50, (byte)p });

            var added = storageA.AddPet("Milo", baseData);
            var withPoses = storageA.SavePosePack(added.Id, poses);

            var archive = PetArchive.ExportData(withPoses, storageA);
            var imported = PetArchive.ImportData(archive, storageB);

            Assert.Equal("Milo", imported.Name);
            Assert.True(imported.HasPosePack);
            foreach (var (pose, expected) in poses)
            {
                Assert.Equal(expected, storageB.LoadPoseImageData(imported, pose));
            }
        }
        finally
        {
            if (Directory.Exists(dirA)) Directory.Delete(dirA, true);
            if (Directory.Exists(dirB)) Directory.Delete(dirB, true);
        }
    }
}
