using System.IO.Compression;
using Pixeval.Extensions.Formats.Images;
using Pixeval.Extensions.SDK.FormatProviders;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Pixeval.Extensions.Formats.Tests;

[TestClass]
public sealed class AnimatedImageFormatProviderExtensionTests
{
    [TestMethod]
    [DataRow(".gif", false)]
    [DataRow(".gif", true)]
    [DataRow(".png", false)]
    [DataRow(".png", true)]
    [DataRow(".webp", false)]
    [DataRow(".webp", true)]
    public async Task FormatImageAsync_MixedStreamTypes_PreservesFramesAndLeavesInputsOpen(
        string extension, bool firstFrameSeekable)
    {
        var provider = ExtensionsHost.Current.Extensions.OfType<AnimatedImageFormatProviderExtensionBase>()
            .Single(provider => provider.FormatExtension == extension);
        var red = new Rgba32(255, 0, 0);
        var blue = new Rgba32(0, 0, 255);
        using var first = CreateFrame(red, firstFrameSeekable);
        using var second = CreateFrame(blue, !firstFrameSeekable);
        var frames = new Dictionary<Stream, int> { [first] = 40, [second] = 130 };
        var destination = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);

        try
        {
            await provider.FormatImageAsync(frames, destination);

            Assert.IsTrue(first.CanRead);
            Assert.IsTrue(second.CanRead);
            using var animation = await Image.LoadAsync<Rgba32>(destination);
            Assert.AreEqual(2, animation.Frames.Count);
            Assert.AreEqual(red, animation.Frames[0][0, 0]);
            Assert.AreEqual(blue, animation.Frames[1][0, 0]);
            Assert.AreEqual(40d, GetDelayMilliseconds(animation.Frames[0], extension), 0.001);
            Assert.AreEqual(130d, GetDelayMilliseconds(animation.Frames[1], extension), 0.001);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    private static Stream CreateFrame(Rgba32 color, bool seekable)
    {
        using var image = new Image<Rgba32>(2, 2, color);
        var bytes = new MemoryStream();
        if (seekable)
        {
            image.SaveAsPng(bytes);
            return bytes; // Leave the stream at EOF so the provider must rewind it.
        }

        using (var compressor = new GZipStream(bytes, CompressionLevel.Fastest, leaveOpen: true))
            image.SaveAsPng(compressor);
        bytes.Position = 0;
        return new GZipStream(bytes, CompressionMode.Decompress);
    }

    private static double GetDelayMilliseconds(ImageFrame frame, string extension) => extension switch
    {
        ".gif" => frame.Metadata.GetGifMetadata().FrameDelay * 10,
        ".png" => frame.Metadata.GetPngMetadata().FrameDelay.ToDouble() * 1000,
        ".webp" => frame.Metadata.GetWebpMetadata().FrameDelay,
        _ => throw new ArgumentOutOfRangeException(nameof(extension))
    };
}
