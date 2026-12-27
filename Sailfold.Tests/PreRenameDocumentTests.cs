using System.Text;
using Sailfold.Core.Import;

namespace Sailfold.Tests;

/// <summary>
/// Documents stored before the Sailfold rename (issue #613) still open. The bytes below were written by the last GuardianEye
/// build from synthetic content and a synthetic key. Never regenerate them with the current code: that would only prove the
/// current code reads its own output.
/// </summary>
public sealed class PreRenameDocumentTests : IDisposable
{
    private const string Content = "Synthetic document written before the rename.\n";
    private const string Hash = "8b7fa0c71a05e258ef7bacad15d946b6bc49fac5587bdb779284000c2dd347ef";
    private const string Whole =
        "R3VhcmRpYW5FeWVEb2N1bWVudAF6ficwtxee9UnGig75ZGeqeQAZMRYMZjqnMxjQ7GGizulc4loJm+KrKaAdVdm7WRKKz/TL1uicCei7CelhTnDjFcQWTJzhWBezmQ==";
    private const string Segmented =
        "R3VhcmRpYW5FeWVTZWdtZW50ZWQBVs0kOCGWUPuato7bvHQDw7b+oYbuRnibSMfoEP8ogFgAAAAAAAAALlDfqwyiI/m3C086jJfcRRJRryrRIab9ykC+OuKq3Kp7Qnj+ZnG39EZV7fNm1/9UR/UTwik+AxujTibDeUviFbI/SOjJPJkkbo3twbp29g==";
    private const string Field = "Oq25C/exfoGy1Rv6JTwiWpTt/H2aScTAdHE68XU04TDZs5/VGVgIS6vQAg==";

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly DocumentFiles _files = new([.. Enumerable.Range(0, 32).Select(i => (byte)i)]);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Stored(string base64)
    {
        var path = Path.Combine(_folder, "stored");
        File.WriteAllBytes(path, Convert.FromBase64String(base64));
        return path;
    }

    [Fact]
    public async Task A_document_stored_before_the_rename_opens() =>
        Assert.Equal(Content, Encoding.UTF8.GetString(await _files.ReadAsync(Stored(Whole), Hash)));

    [Fact]
    public async Task A_large_file_stored_before_the_rename_opens()
    {
        await using var content = _files.OpenSegmented(Stored(Segmented), Hash, Content.Length);
        Assert.Equal(Content, await new StreamReader(content).ReadToEndAsync());
    }

    [Fact]
    public void A_protected_field_stored_before_the_rename_opens() =>
        Assert.Equal(
            "synthetic field",
            _files.OpenField(Convert.FromBase64String(Field), Guid.Parse("11111111-2222-3333-4444-555555555555"))
        );
}
