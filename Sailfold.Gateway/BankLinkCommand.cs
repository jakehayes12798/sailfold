using Sailfold.Core.Auditing;
using Sailfold.Core.Configuration;
using Sailfold.Data;
using Sailfold.Lens.Finance;
using Sailfold.Lens.Finance.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Gateway;

/// <summary>The host commands that export and import linked banks (<see cref="BankLinkTransfer">BankLinkTransfer</see>).</summary>
public static class BankLinkCommand
{
    /// <summary>The argument that writes the carry-over file.</summary>
    public const string ExportVerb = "--export-bank-links";

    /// <summary>The argument that reads the carry-over file.</summary>
    public const string ImportVerb = "--import-bank-links";

    /// <summary>Runs the export or the import named in the arguments, reporting what happened.</summary>
    /// <param name="args">The process arguments; the file path follows the verb.</param>
    /// <param name="builder">The host builder holding the configuration of the database to use.</param>
    /// <param name="output">Where the result or the failure is written.</param>
    /// <returns>The process exit code: 0 on success, 2 without a file path, 1 on any other failure.</returns>
    public static async Task<int> RunAsync(string[] args, HostApplicationBuilder builder, TextWriter output)
    {
        var exporting = args.Contains(ExportVerb);
        var verb = exporting ? ExportVerb : ImportVerb;
        var file = args.SkipWhile(a => a != verb).Skip(1).FirstOrDefault();
        if (file is null)
        {
            output.WriteLine($"{verb} needs a file path. Next step: run it as {verb} <path>, with a path outside the repository.");
            return 2;
        }

        try
        {
            var connectionString = DatabaseConnection.Resolve(builder.Configuration, "Sailfold.Gateway");
            if (exporting)
            {
                var links = await BankLinkTransfer.ReadAsync(connectionString);
                // CreateNew: a second export, run after switching to the empty database, must not wipe the first.
                await using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                await using (var writer = new StreamWriter(stream))
                    await writer.WriteAsync(BankLinkTransfer.Serialize(links));
                output.WriteLine($"Exported {links.Count} linked bank(s). The file names people and banks, so keep it private and delete it after the import.");
            }
            else
            {
                var text = await File.ReadAllTextAsync(file);
                builder.Services.AddFinanceLens(connectionString, builder.Configuration);
                using var host = builder.Build();
                using var scope = AuditContext.Begin("bank-link-import", "host", Guid.NewGuid().ToString("N"));
                var done = await BankLinkTransfer.ImportAsync(
                    BankLinkTransfer.Parse(text),
                    host.Services.GetRequiredService<IDbContextFactory<CoreDbContext>>(),
                    host.Services.GetRequiredService<IDbContextFactory<FinanceDbContext>>(),
                    host.Services.GetRequiredKeyedService<ISecretStore>(FinanceServiceCollectionExtensions.PlaidTokenStoreKey)
                );
                output.WriteLine(
                    $"Imported {done.Added} bank(s); {done.AlreadyThere} already there; {done.Disconnected} disconnected and left out. Sync each bank to read its history again."
                );
            }
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or Npgsql.NpgsqlException or DbUpdateException)
        {
            var inner = ex.InnerException is { } cause ? $" ({cause.Message})" : "";
            output.WriteLine($"{verb} failed: {ex.Message}{inner} Next step: fix that cause and run it again.");
            return 1;
        }
    }
}
