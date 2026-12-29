using System.Diagnostics;

namespace Sailfold.Tests;

/// <summary>
/// A project opts out of runtime-native async by setting <c>UseRuntimeAsync</c> to false in its own project file. MSBuild reads
/// <c>Directory.Build.props</c> before the project body, so the shared setting must be decided after it. These tests evaluate a
/// throwaway project against the repository's two <c>Directory.Build</c> files. They need the .NET SDK but no restore or database.
/// </summary>
public class RuntimeAsyncOptOutTests
{
    /// <summary>Runtime async is on by default and off when a project opts out; unrelated <c>Features</c> values keep it on.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData("<UseRuntimeAsync>false</UseRuntimeAsync>", false)]
    [InlineData("<Features>strict</Features>", true)]
    public async Task A_project_file_decides_whether_runtime_async_is_on(string property, bool expected)
    {
        var folder = Directory.CreateTempSubdirectory("sailfold-runtime-async-");
        try
        {
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets" })
                File.Copy(Path.Combine(TestRepository.Root(), name), Path.Combine(folder.FullName, name));
            await File.WriteAllTextAsync(
                Path.Combine(folder.FullName, "Probe.csproj"),
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    {property}
                  </PropertyGroup>
                </Project>
                """,
                TestContext.Current.CancellationToken
            );

            var features = await EvaluateFeaturesAsync(folder.FullName);

            Assert.Equal(expected, features.Split(';').Contains("runtime-async=on"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static async Task<string> EvaluateFeaturesAsync(string folder)
    {
        var start = new ProcessStartInfo("dotnet", ["msbuild", "Probe.csproj", "-getProperty:Features"])
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process =
            Process.Start(start)
            ?? throw new InvalidOperationException("Could not start 'dotnet msbuild'. Put the .NET SDK on PATH and rerun.");
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(
            process.ExitCode == 0,
            $"'dotnet msbuild -getProperty:Features' exited with {process.ExitCode}: {await output}{await error}. "
                + "Fix what MSBuild names and rerun."
        );
        return (await output).Trim();
    }
}
