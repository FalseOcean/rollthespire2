// Synthetic saves, diagnostics and drafts must not accumulate in the source tree.
internal sealed class TestProfile : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("rt2-test-").FullName;
    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
