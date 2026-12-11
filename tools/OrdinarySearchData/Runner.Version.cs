using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using MegaCrit.Sts2.Core.Models;

public partial class Runner
{
    // PCK supplies localization to the detached host. Select numerical data by
    // the actual sts2 implementation. Older assets must never borrow its version.
    static string VerifiedAssemblyVersion(string path)
    {
        using var stream = File.OpenRead(path);
        string sha = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        if (metadata.GetGuid(metadata.GetModuleDefinition().Mvid) != typeof(ModelDb).Module.ModuleVersionId)
            throw new InvalidDataException("Loaded game assembly differs from generator input");
        return sha switch
        {
            "395DC11003EA6ABED934D9CE13CEC62C151715B30399A0D7805978A4E3BDBBF0" => "0.115.0",
            "DDCEB87905B6096DEB7BE975922E24A53992453675DF26DF545B1C46B1826C5D" => "0.114.0",
            "62ECBE91093E1FA862DE4329AAC865209DCB297804CAF0F0520D92D8C0B4A9C3" => "0.113.1",
            "A6CC282C52B96AD2E01D5692B1144B33AA8E3BA4E969582F648ECB13B2F751D7" => "0.113.0",
            "0861BFA1DF347538D932F22D580E75420F08082792EB914E53B4882764ACDBE9" => "0.111.0",
            "3FB1FA1BF0249087B706A5D0F062A60579E2F5B08DF4EE477DDD6F2607F654D5" => "0.111.1",
            _ => throw new InvalidDataException("No reviewed native binary: " + sha)
        };
    }
}
