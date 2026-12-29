using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Pets.Services;

namespace Sailfold.Tests;

/// <summary>What a caller is told when a stored pet document cannot be read.</summary>
public sealed class DocumentStoreReadTests
{
    /// <summary>A missing stored file is reported by error type, without the host path the system message carries.</summary>
    [Fact]
    public async Task A_missing_stored_file_does_not_name_the_host_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "sailfold-read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "pets"));
        try
        {
            var store = new DocumentStore(null!, root);
            var document = new SourceDocument
            {
                FileName = "synthetic.pdf",
                StoragePath = "pets/missing.pdf",
                Sha256 = new string('0', 64),
            };

            var error = await Assert.ThrowsAsync<ToolException>(() => store.ReadAsync(document));

            Assert.Contains("synthetic.pdf", error.Message);
            Assert.Contains("Restore it from a backup", error.Message);
            Assert.DoesNotContain(root, error.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
