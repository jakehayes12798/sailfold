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
        const string grant = "GRANT DELETE ON core.call_recording TO __ROLE__;";

        var revokeIndex = installer.IndexOf(
            "REVOKE ALL ON %I.%I FROM __ROLE__",
            StringComparison.Ordinal
        );
        var grantIndex = installer.IndexOf(grant, StringComparison.Ordinal);

        Assert.True(grantIndex > revokeIndex && revokeIndex >= 0);
        Assert.Contains("'core.call_recording_audit',", installer, StringComparison.Ordinal);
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
        Assert.DoesNotContain("GRANT DELETE ON core.monitor_event", installer, StringComparison.Ordinal);
    }

    /// <summary>Confirms the service role can release a push delivery claim and drop a shared phone's earlier enrollment.</summary>
    [Theory]
    [InlineData("core.push_registration")]
    [InlineData("core.push_delivery")]
    [InlineData("core.host_alert_delivery")]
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

    /// <summary>Confirms <c>bills</c> gets its grants from the same two lists as the other schemas, with no statement of its own.</summary>
    [Fact]
    public void Installer_grants_bills_like_the_other_schemas()
    {
        var repositoryRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
        );
        var statements = RoleSql(repositoryRoot)
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith("--", StringComparison.Ordinal) && line.Contains("bills", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(2, statements.Count);
        Assert.StartsWith("GRANT USAGE ON SCHEMA core,", statements[0]);
        Assert.StartsWith("FOR t IN SELECT schemaname, tablename FROM pg_tables WHERE schemaname IN ('core',", statements[1]);
    }

    private static string RoleSql(string repositoryRoot) =>
        File.ReadAllText(Path.Combine(repositoryRoot, "scripts", "sql", "gateway-role.sql"));
}
