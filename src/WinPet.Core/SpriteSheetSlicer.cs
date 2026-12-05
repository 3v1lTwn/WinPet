using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace WinPet.Core;

public enum SpriteStyle
{
    Photorealistic,
    ThreeDCharacter,
    PixelArt
}

public enum SpriteSheetLayout
{
    Grid4x3,
    Grid4x2,
    Grid3x2,
    Grid2x2
}

public static class SpriteSheetPromptBuilder
{
    public static string BuildPrompt(SpriteStyle style, SpriteSheetLayout layout = SpriteSheetLayout.Grid4x3)
    {
        var styleDesc = style switch
        {
            SpriteStyle.Photorealistic =>
                "ultra-realistic real-life studio photograph (NOT cartoon, NOT 3D render, NOT illustration), preserving exact real fur/feather texture, breed, markings, colors, eye color, and face",
            SpriteStyle.ThreeDCharacter =>
                "charming 3D Pixar-style animated character render with soft studio lighting, expressive eyes, and exact fur/feather colors and markings from my photo",
            SpriteStyle.PixelArt =>
                "crisp 32-bit retro pixel art sprite with clean dark outlines and exact fur/feather colors and markings from my photo",
            _ => "clean studio illustration matching my pet's exact appearance"
        };

        var gridSpec = layout switch
        {
            SpriteSheetLayout.Grid4x3 => """
Arrange exactly 12 equal-sized poses in a clean 4 columns x 3 rows grid (4:3 landscape aspect ratio):
- Row 1, Col 1: Walk Cycle Frame 1 (contact) — walking to the RIGHT, front-right leg reaching forward, back-left leg pushing off, side profile.
- Row 1, Col 2: Walk Cycle Frame 2 (down/passing) — walking to the RIGHT, front-right paw planted, body slightly lower, side profile.
- Row 1, Col 3: Walk Cycle Frame 3 (contact opposite) — walking to the RIGHT, front-left leg reaching forward, back-right leg pushing off, side profile.
- Row 1, Col 4: Walk Cycle Frame 4 (passing opposite) — walking to the RIGHT, front-left paw planted, hind legs crossing, side profile.
- Row 2, Col 1: Run / Sprint Frame 1 (extended) — fast playful run to the RIGHT, legs stretched out, ears forward, side profile.
- Row 2, Col 2: Run / Sprint Frame 2 (gathered) — fast playful run to the RIGHT, paws tucked under body mid-stride, side profile.
- Row 2, Col 3: Jump / Leap — joyful mid-air leap to the RIGHT, front paws reaching up and forward, side profile.
- Row 2, Col 4: Idle Alert — standing or sitting attentively facing RIGHT, ears perked up, curious expression.
- Row 3, Col 1: Idle Relaxed — standing calmly facing RIGHT, relaxed posture, full body visible.
- Row 3, Col 2: Playful / Happy — excited playful pose facing RIGHT, batting joyfully with a raised front paw as if chasing a ball (do NOT draw a ball, only the pet).
- Row 3, Col 3: Eating Treat — happily eating/nibbling a treat on the ground facing RIGHT, head lowered slightly, contented happy eyes (do NOT draw a bowl or food prop, only the pet).
- Row 3, Col 4: Sleeping — curled up peacefully asleep on the floor, eyes closed, facing RIGHT.
""",
            SpriteSheetLayout.Grid4x2 => """
Arrange exactly 8 equal-sized poses in a clean 4 columns x 2 rows grid (16:9 landscape aspect ratio):
- Row 1, Col 1: Walk 1 (front-right leg forward), side profile facing RIGHT.
- Row 1, Col 2: Walk 2 (passing stride), side profile facing RIGHT.
- Row 1, Col 3: Walk 3 (front-left leg forward), side profile facing RIGHT.
- Row 1, Col 4: Walk 4 (opposite passing stride), side profile facing RIGHT.
- Row 2, Col 1: Idle standing calmly facing RIGHT.
- Row 2, Col 2: Playful happy pose with raised front paw facing RIGHT (NO ball prop).
- Row 2, Col 3: Happily eating a treat on the ground facing RIGHT (NO bowl/food prop).
- Row 2, Col 4: Curled up peacefully asleep, eyes closed, facing RIGHT.
""",
            SpriteSheetLayout.Grid3x2 => """
Arrange exactly 6 equal-sized poses in a clean 3 columns x 2 rows grid (16:9 landscape aspect ratio):
- Top-Left: Standing calmly alert facing RIGHT.
- Top-Center: Mid-stride walking to the RIGHT, side profile.
- Top-Right: Opposite walking stride to the RIGHT, side profile.
- Bottom-Left: Playful excited pose with raised paw facing RIGHT (NO ball prop).
- Bottom-Center: Happily eating a treat on the ground facing RIGHT (NO food prop).
- Bottom-Right: Curled up peacefully asleep, eyes closed, facing RIGHT.
""",
            _ => """
Arrange exactly 4 equal-sized poses in a clean 2 columns x 2 rows grid (1:1 square aspect ratio):
- Top-Left: Standing calmly facing RIGHT.
- Top-Right: Walking stride to the RIGHT, side profile.
- Bottom-Left: Playful happy pose facing RIGHT (NO props).
- Bottom-Right: Curled up peacefully asleep, eyes closed, facing RIGHT.
"""
        };

        return $"""
Turn my pet in this photo into a desktop companion sprite sheet in {styleDesc}.

IMPORTANT RULES:
1. Even if my reference photo is cropped or only shows part of my pet, reconstruct the COMPLETE full body from head to paws/feet and tail naturally.
2. Keep the exact same pet identity, proportions, and consistent size across every cell.
3. Pure flat solid white background (#FFFFFF) everywhere — NO grid lines, NO borders, NO frames, NO text labels, NO numbers, NO floor shadows, NO props.
4. Leave clean white breathing room around each pose so poses never touch or overlap each other.

{gridSpec.Trim()}
""";
    }
}

public static class SpriteSheetSlicer
{
    public static (int Cols, int Rows, PetPose[] Poses) LayoutSpec(SpriteSheetLayout layout) => layout switch
    {
        SpriteSheetLayout.Grid4x3 => (4, 3, [
            PetPose.Walk1, PetPose.Walk2, PetPose.Walk3, PetPose.Walk4,
            PetPose.Run1, PetPose.Run2, PetPose.Jump, PetPose.IdleAlert,
            PetPose.Idle, PetPose.Happy, PetPose.Eating, PetPose.Sleeping
        ]),
        SpriteSheetLayout.Grid4x2 => (4, 2, [
            PetPose.Walk1, PetPose.Walk2, PetPose.Walk3, PetPose.Walk4,
            PetPose.Idle, PetPose.Happy, PetPose.Eating, PetPose.Sleeping
        ]),
        SpriteSheetLayout.Grid3x2 => (3, 2, [
            PetPose.Idle, PetPose.Walk1, PetPose.Walk2,
            PetPose.Happy, PetPose.Eating, PetPose.Sleeping
        ]),
        _ => (2, 2, [
            PetPose.Idle, PetPose.Walk1, PetPose.Happy, PetPose.Sleeping
        ])
    };

    public static Dictionary<PetPose, byte[]> Slice(
        byte[] imageBytes,
        SpriteSheetLayout layout = SpriteSheetLayout.Grid4x3,
        bool removeBackground = true,
        int outputDimension = 256)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            throw new ArgumentException("Image data is empty.", nameof(imageBytes));
        }

        using var source = Image.Load<Rgba32>(imageBytes);
        source.Mutate(ctx => ctx.AutoOrient());

        var (cols, rows, poses) = LayoutSpec(layout);
        if (source.Width < cols * 32 || source.Height < rows * 32)
        {
            throw new InvalidOperationException(
                $"Sprite sheet ({source.Width}x{source.Height}) is too small for {cols}x{rows} layout.");
        }

        var cellW = source.Width / cols;
        var cellH = source.Height / rows;
        var trimmedCells = new List<(PetPose Pose, Image<Rgba32> Image)>(poses.Length);

        try
        {
            for (var i = 0; i < poses.Length; i++)
            {
                var col = i % cols;
                var row = i / cols;
                var rect = new Rectangle(col * cellW, row * cellH, cellW, cellH);
                var cell = source.Clone(ctx => ctx.Crop(rect));

                if (removeBackground)
                {
                    RemoveBorderConnectedWhiteBackground(cell);
                    DefringeWhiteEdges(cell);
                }

                var trimmed = TrimTransparentBorders(cell);
                cell.Dispose();
                trimmedCells.Add((poses[i], trimmed));
            }

            // Shared body-height scaling across all poses so frames never pop in size
            var referenceExtent = 1.0;
            foreach (var (_, img) in trimmedCells)
            {
                referenceExtent = Math.Max(referenceExtent, Math.Max(img.Width, img.Height));
            }

            var targetSpan = Math.Max(64, outputDimension) * 0.90;
            var sharedScale = targetSpan / referenceExtent;
            var result = new Dictionary<PetPose, byte[]>(poses.Length);

            foreach (var (pose, trimmed) in trimmedCells)
            {
                var scaledW = Math.Max(1, (int)Math.Round(trimmed.Width * sharedScale));
                var scaledH = Math.Max(1, (int)Math.Round(trimmed.Height * sharedScale));

                using var canvas = new Image<Rgba32>(outputDimension, outputDimension, new Rgba32(0, 0, 0, 0));
                using var resized = trimmed.Clone(ctx => ctx.Resize(scaledW, scaledH));

                // Anchor feet consistently near the bottom center
                var offsetX = (outputDimension - scaledW) / 2;
                var offsetY = Math.Max(0, outputDimension - scaledH - (int)(outputDimension * 0.04));
                canvas.Mutate(ctx => ctx.DrawImage(resized, new Point(offsetX, offsetY), 1.0f));

                using var ms = new MemoryStream();
                canvas.SaveAsPng(ms);
                result[pose] = ms.ToArray();
            }

            return result;
        }
        finally
        {
            foreach (var (_, img) in trimmedCells)
            {
                img.Dispose();
            }
        }
    }

    /// <summary>
    /// Border-seeded BFS flood-fill removes pure/near-white studio backgrounds while preserving white fur inside the pet.
    /// </summary>
    public static void RemoveBorderConnectedWhiteBackground(Image<Rgba32> image)
    {
        var w = image.Width;
        var h = image.Height;
        var visited = new bool[w * h];
        var queue = new Queue<(int X, int Y)>();

        bool IsNearWhite(Rgba32 p)
        {
            if (p.A < 10) return true;
            var minC = Math.Min(p.R, Math.Min(p.G, p.B));
            var maxC = Math.Max(p.R, Math.Max(p.G, p.B));
            var chroma = maxC - minC;
            return minC >= 224 && chroma <= 26;
        }

        void TryEnqueue(int x, int y)
        {
            var idx = y * w + x;
            if (visited[idx]) return;
            if (!IsNearWhite(image[x, y])) return;
            visited[idx] = true;
            queue.Enqueue((x, y));
        }

        for (var x = 0; x < w; x++)
        {
            TryEnqueue(x, 0);
            TryEnqueue(x, h - 1);
        }
        for (var y = 0; y < h; y++)
        {
            TryEnqueue(0, y);
            TryEnqueue(w - 1, y);
        }

        while (queue.Count > 0)
        {
            var (cx, cy) = queue.Dequeue();
            image[cx, cy] = new Rgba32(0, 0, 0, 0);

            if (cx > 0) TryEnqueue(cx - 1, cy);
            if (cx + 1 < w) TryEnqueue(cx + 1, cy);
            if (cy > 0) TryEnqueue(cx, cy - 1);
            if (cy + 1 < h) TryEnqueue(cx, cy + 1);
        }
    }

    /// <summary>
    /// Softens 1px white matte fringes along newly transparent boundaries.
    /// </summary>
    private static void DefringeWhiteEdges(Image<Rgba32> image)
    {
        var w = image.Width;
        var h = image.Height;
        var toFade = new List<(int X, int Y, byte NewAlpha)>();

        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var p = image[x, y];
                if (p.A < 20) continue;

                var touchesTransparent =
                    image[x - 1, y].A < 10 || image[x + 1, y].A < 10 ||
                    image[x, y - 1].A < 10 || image[x, y + 1].A < 10;
                if (!touchesTransparent) continue;

                var minC = Math.Min(p.R, Math.Min(p.G, p.B));
                var maxC = Math.Max(p.R, Math.Max(p.G, p.B));
                if (minC >= 205 && (maxC - minC) <= 32)
                {
                    var factor = Math.Clamp((245 - minC) / 40.0, 0.0, 1.0);
                    toFade.Add((x, y, (byte)(p.A * factor * 0.55)));
                }
            }
        }

        foreach (var (x, y, a) in toFade)
        {
            var p = image[x, y];
            image[x, y] = new Rgba32(p.R, p.G, p.B, a);
        }
    }

    private static Image<Rgba32> TrimTransparentBorders(Image<Rgba32> image)
    {
        int minX = image.Width, minY = image.Height, maxX = -1, maxY = -1;
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image[x, y].A > 14)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY)
        {
            return image.Clone();
        }

        var crop = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
        return image.Clone(ctx => ctx.Crop(crop));
    }
}
