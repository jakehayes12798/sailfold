using System.Text.RegularExpressions;
using Sailfold.Data;

namespace Sailfold.Tests;

/// <summary>Verifies least-privilege database grants in the Gateway service installer.</summary>
public sealed class GatewayRolePermissionTests
{
    /// <summary>Confirms the service role receives the record-level delete grants needed for credit-report cleanup.</summary>
    [Fact]
    public void Installer_grants_delete_on_credit_reports_after_restricting_table_privileges()
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var installer = RoleSql(repositoryRoot);
        const string grant = "GRANT DELETE ON finance.credit_report TO __ROLE__;";

        var revokeIndex = installer.IndexOf(
            "REVOKE ALL ON %I.%I FROM __ROLE__",
            StringComparison.Ordinal
        );
        var grantIndex = installer.IndexOf(grant, StringComparison.Ordinal);

        Assert.True(revokeIndex >= 0, "The installer must revoke broad privileges before grants.");
        Assert.True(
            grantIndex > revokeIndex,
            "The report delete grant must follow the role revocation loop."
        );
        Assert.True(
            installer.IndexOf(
                "GRANT DELETE ON finance.liability TO __ROLE__;",
                StringComparison.Ordinal
            ) > revokeIndex,
            "The liability delete grant must follow the role revocation loop."
        );
        Assert.DoesNotContain(
            "GRANT DELETE ON finance TO __ROLE__",
            installer,
            StringComparison.Ordinal
        );
    }

    /// <summary>Confirms the service role can delete a call recording row but can only add to the append-only recording audit.</summary>
    [Fact]
    public void Installer_lets_the_service_delete_recordings_but_only_append_to_their_audit()
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var installer = RoleSql(repositoryRoot);
        const string grant = "GRANT DELETE ON calls.recording TO __ROLE__;";

        var revokeIndex = installer.IndexOf(
            "REVOKE ALL ON %I.%I FROM __ROLE__",
            StringComparison.Ordinal
        );
        var grantIndex = installer.IndexOf(grant, StringComparison.Ordinal);

        Assert.True(grantIndex > revokeIndex && revokeIndex >= 0);
        Assert.Contains("'calls.audit',", installer, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "GRANT DELETE ON core TO __ROLE__",
            installer,
            StringComparison.Ordinal
        );
    }

    /// <summary>Confirms the installer gives the service and the interactive account modify access to the recordings folder.</summary>
    [Fact]
    public void Installer_grants_both_accounts_modify_access_to_the_recordings_folder()
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var scripts = Path.Combine(repositoryRoot, "scripts");
        var installer = File.ReadAllText(Path.Combine(scripts, "install-gateway-service.ps1"));
        var documentAcl = File.ReadAllText(Path.Combine(scripts, "gateway-document-acl.ps1"));

        Assert.Contains("Set-GatewayDocumentFolderAcl ", installer, StringComparison.Ordinal);
        Assert.Matches(@"\$writable = [^\r\n]*'recordings'", documentAcl);
        Assert.Contains(
            "-InteractiveAccess M -ServiceAccount $ServiceAccount -ServiceAccess M",
            documentAcl,
            StringComparison.Ordinal
        );
    }

    /// <summary>Confirms the service role can run the pruning function but gets no direct delete on the append-only logs.</summary>
    [Fact]
    public void Installer_lets_the_service_prune_only_through_the_function()
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var installer = RoleSql(repositoryRoot);

        Assert.Contains("GRANT EXECUTE ON FUNCTION core.prune_old_records(text) TO __ROLE__;", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("GRANT DELETE ON core.access_log", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("GRANT DELETE ON mobile.monitor_event", installer, StringComparison.Ordinal);
    }

    /// <summary>Confirms the service role can release a push delivery claim and drop a shared phone's earlier enrollment.</summary>
    [Theory]
    [InlineData("notifications.push_registration")]
    [InlineData("notifications.push_delivery")]
    [InlineData("notifications.host_alert_delivery")]
    [InlineData("wellness.usage_day, wellness.usage_app")]
    public void Installer_grants_the_push_deletes_dispatch_and_enrollment_need(string table)
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var installer = RoleSql(repositoryRoot);

        var revokeIndex = installer.IndexOf(
            "REVOKE ALL ON %I.%I FROM __ROLE__",
            StringComparison.Ordinal
        );
        var grantIndex = installer.IndexOf(
            $"GRANT DELETE ON {table} TO __ROLE__;",
            StringComparison.Ordinal
        );

        Assert.True(revokeIndex >= 0 && grantIndex > revokeIndex);
    }

    /// <summary>Confirms the service role may only read stored bill history, and that a host without the bills schema still installs.</summary>
    [Fact]
    public void Installer_gives_the_service_read_only_access_to_bills()
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var statements = RoleSql(repositoryRoot)
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith("--", StringComparison.Ordinal))
            .ToList();
        var start = statements.FindIndex(line =>
            line.Contains("nspname = 'bills'", StringComparison.Ordinal)
        );
        Assert.True(start >= 0, "The bills grants must be skipped when the schema does not exist.");
        var block = statements
            .Skip(start)
            .TakeWhile(line => line != "END $$;")
            .ToList();

        Assert.Contains("GRANT USAGE ON SCHEMA bills TO __ROLE__;", block);
        Assert.Contains(
            "EXECUTE format('GRANT SELECT ON %I.%I TO __ROLE__', t.schemaname, t.tablename);",
            block
        );
        // No other statement may hand the role anything on the bills schema.
        Assert.DoesNotContain(
            statements,
            line =>
                line.StartsWith("GRANT", StringComparison.Ordinal)
                && line.Contains("bills", StringComparison.Ordinal)
                && line != "GRANT USAGE ON SCHEMA bills TO __ROLE__;"
        );
        Assert.DoesNotContain(
            block,
            line =>
                line.Contains("INSERT", StringComparison.Ordinal)
                || line.Contains("UPDATE", StringComparison.Ordinal)
                || line.Contains("DELETE", StringComparison.Ordinal)
        );
    }

    /// <summary>Confirms the role script grants use of, and table privileges in, every schema the Gateway reads and writes.</summary>
    [Fact]
    public void Installer_covers_every_household_schema()
    {
        var installer = RoleSql(RepositoryRoot());
        var usage = Regex.Match(installer, @"GRANT USAGE ON SCHEMA ([^;]*?) TO __ROLE__;").Groups[1].Value;
        var loop = Regex.Match(installer, @"FROM pg_tables WHERE schemaname IN \(([^)]*)\) LOOP").Groups[1].Value;

        Assert.Equal(DatabaseSchemas.Household.Order(StringComparer.Ordinal), Names(usage));
        Assert.Equal(DatabaseSchemas.Household.Order(StringComparer.Ordinal), Names(loop));
    }

    /// <summary>Confirms the role script's append-only list is the one the database model uses.</summary>
    [Fact]
    public void Installer_only_appends_to_every_append_only_table()
    {
        var list = Regex.Match(RoleSql(RepositoryRoot()), @"t\.tablename IN \(([^)]*)\) THEN").Groups[1].Value;

        Assert.Equal(DatabaseNaming.AppendOnlyTables.Order(StringComparer.Ordinal), Names(list));
    }

    private static IEnumerable<string> Names(string list) =>
        list.Split(',').Select(name => name.Trim().Trim('\'')).Order(StringComparer.Ordinal);

    private static string RepositoryRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static string RoleSql(string repositoryRoot) =>
        File.ReadAllText(Path.Combine(repositoryRoot, "scripts", "sql", "gateway-role.sql"));
}
