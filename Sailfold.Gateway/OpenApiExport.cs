using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Sailfold.Gateway;

/// <summary>
/// <c>--export-openapi &lt;file&gt;</c>: starts the Gateway on a throwaway loopback port, writes its OpenAPI document and stops.
/// It runs on made-up settings, so it needs no secrets, database or sign-in provider, and reads none of the installed ones.
/// </summary>
internal static class OpenApiExport
{
    /// <summary>The command-line switch.</summary>
    internal const string Switch = "--export-openapi";

    /// <summary>The file named after <see cref="Switch">Switch</see>, or null when this is an ordinary run.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The full path to write, or null.</returns>
    /// <exception cref="InvalidOperationException">The switch names no file.</exception>
    internal static string? TargetOf(string[] args)
    {
        var at = Array.IndexOf(args, Switch);
        if (at < 0)
            return null;
        return at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal)
            ? Path.GetFullPath(args[at + 1])
            : throw new InvalidOperationException(
                $"{Switch} needs the file to write, for example: {Switch} artifacts/openapi.json"
            );
    }

    /// <summary>
    /// Replaces every setting with harmless made-up ones. Environment variables, files and the command line are dropped, so
    /// no installed secret reference is followed.
    /// </summary>
    /// <param name="builder">The builder, after every other configuration source was added.</param>
    internal static void UseMadeUpSettings(WebApplicationBuilder builder)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "guardianeye-openapi");
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Gateway:ListenUrl"] = "http://127.0.0.1:0",
                ["Gateway:PublicUrl"] = "https://openapi.invalid",
                ["Gateway:Authority"] = "https://openapi.invalid/",
                ["Gateway:Users:0:Subject"] = "https://openapi.invalid/|document",
                ["Gateway:Users:0:Name"] = "Document",
                ["Gateway:ApiDocs:Enabled"] = "false",
                ["GuardianEye:Database:ConnectionString"] = "Host=openapi.invalid;Database=none;Username=none",
                ["GuardianEye:Documents:Root"] = Path.Combine(scratch, "documents"),
                ["GuardianEye:Attachments:Root"] = Path.Combine(scratch, "attachments"),
                ["GuardianEye:Logging:FilePath"] = Path.Combine(scratch, "export.log"),
            }
        );
    }

    /// <summary>Removes GuardianEye's background workers, so nothing connects anywhere. Call after they are registered.</summary>
    /// <param name="services">The service collection.</param>
    internal static void RemoveBackgroundWorkers(IServiceCollection services)
    {
        foreach (
            var worker in services
                .Where(s => s.ServiceType == typeof(IHostedService) && !s.IsKeyedService)
                .Where(s =>
                    (s.ImplementationType ?? s.ImplementationFactory?.Method.DeclaringType ?? s.ImplementationInstance?.GetType())
                        ?.Assembly.GetName()
                        .Name
                        // The executables keep the old assembly name; the libraries have the new one.
                        is { } name
                    && (name.StartsWith("Sailfold.", StringComparison.Ordinal) || name.StartsWith("GuardianEye.", StringComparison.Ordinal))
                )
                .ToList()
        )
            services.Remove(worker);
    }

    /// <summary>Writes the document of a started application as OpenAPI 3.1 JSON with line feeds on every platform.</summary>
    /// <param name="services">The started application's services.</param>
    /// <param name="path">The file to write.</param>
    /// <returns>The write.</returns>
    internal static async Task WriteAsync(IServiceProvider services, string path)
    {
        var provider = services.GetRequiredKeyedService<IOpenApiDocumentProvider>(ApiDocs.DocumentName);
        var document = await provider.GetOpenApiDocumentAsync();
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json.ReplaceLineEndings("\n") + "\n");
    }
}
