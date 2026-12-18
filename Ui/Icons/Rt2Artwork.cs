using Godot;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Ui.Icons;

internal static class Rt2Artwork
{
    internal const int HeaderSize = 42;
    private const string HeaderResource = "RolltheSpire2.Assets.Icons.Rt2Header.png";
    private static readonly Lazy<Texture2D?> HeaderTexture = new(LoadHeader);
    internal static Texture2D? Header => HeaderTexture.Value;

    private static Texture2D? LoadHeader()
    {
        try
        {
            using var image = LoadPng(HeaderResource);
            image.FixAlphaEdges();
            image.Resize(HeaderSize * 4, HeaderSize * 4, Image.Interpolation.Lanczos);
            image.GenerateMipmaps();
            return ImageTexture.CreateFromImage(image);
        }
        catch (Exception ex)
        {
            RuntimeLog.WarnException($"headerIconMissing=true;resource={HeaderResource};display=title-only", ex);
            return null;
        }
    }

    // Both approved SVGs use masks and filters. Load the verified PNG exports.
    internal static Image LoadPng(string resource)
    {
        using Stream stream = typeof(Rt2Artwork).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded icon is missing: {resource}");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var image = new Image();
        Error error = image.LoadPngFromBuffer(buffer.ToArray());
        if (error == Error.Ok) return image;
        image.Dispose();
        throw new InvalidOperationException($"Embedded icon could not decode: {resource};error={error}");
    }
}
