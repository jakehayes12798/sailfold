namespace Sailfold.Tests;

/// <summary>Finds the checked-out repository, for tests that read its source files or scripts.</summary>
internal static class TestRepository
{
    /// <summary>The folder holding <c>Sailfold.slnx</c>.</summary>
    /// <returns>The repository root.</returns>
    /// <exception cref="DirectoryNotFoundException">No folder above the test binaries holds the solution.</exception>
    public static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Sailfold.slnx")))
                return directory.FullName;
        throw new DirectoryNotFoundException(
            $"Could not find Sailfold.slnx above '{AppContext.BaseDirectory}'. Run the tests from a build inside the repository checkout."
        );
    }
}
