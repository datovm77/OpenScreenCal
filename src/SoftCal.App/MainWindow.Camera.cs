using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoftCal.Core.Analysis;
using SoftCal.Core.Instruments;
using SoftCal.Instruments.Webcam;

namespace SoftCal.App;

/// <summary>The desktop displays its invitation without opening a webcam.</summary>
public partial class MainWindow
{
    private void ListCameras() => ShowCameraKind();

    /// <summary>The camera's picture for the eye: its levels stretched from the darkest to the brightest hundredth, so a
    /// dim one (a camera locked for measuring) still shows the grid. Only what is shown changes, never what is
    /// measured.</summary>
    private static BitmapSource ToBitmap(RoiImage image)
    {
        var histogram = new int[256];
        foreach (var value in image.Pixels)
        {
            histogram[(int)Math.Clamp(value, 0, 255)]++;
        }

        int Level(double fraction)
        {
            var count = 0;
            for (var level = 0; level < 256; level++)
            {
                count += histogram[level];
                if (count > fraction * image.Pixels.Count)
                {
                    return level;
                }
            }

            return 255;
        }

        var (low, high) = (Level(0.01), Level(0.99));
        var stretch = high - low >= 8;
        var pixels = new byte[image.Width * image.Height];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = (byte)Math.Clamp(stretch ? (image.Pixels[i] - low) * 230.0 / (high - low) : image.Pixels[i], 0, 255);
        }

        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Gray8, null, pixels, image.Width);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The camera's placement in words, for the camera step and the camera moves of a measurement (the level
    /// over the picture shows the same).</summary>
    private static string PlacementText(PlacementView view) => !view.Found
        ? "The outlined area is not in view: rest the camera on it."
        : view.Square switch
        {
            true => "On the area ✓  ·  Straight ✓",
            false => "On the area ✓  ·  Tilted: press the side nearest the dot toward the screen.",
            null => "On the area ✓  ·  Move it a little to check it is straight.",
        };
}
