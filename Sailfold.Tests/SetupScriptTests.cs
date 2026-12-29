using System.Diagnostics;

namespace Sailfold.Tests;

/// <summary>Checks that the setup scripts keep tokens, secret values and database passwords out of files, output and command lines.</summary>
public sealed class SetupScriptTests
{
    private const string Token = "synthetic-access-token";
    private const string SecretValue = "synthetic-secret-value";

    /// <summary>Runs the whole Secrets Manager wizard against stand-in tools, in a temporary copy of the repository layout.</summary>
    /// <param name="token">What is pasted at the token prompt; empty means Enter with no token saved anywhere.</param>
    /// <returns>A task that completes when the wizard has exited and been checked.</returns>
    [Theory]
    [InlineData(Token)]
    [InlineData("")]
    public async Task Secrets_wizard_keeps_the_token_and_values_off_disk_and_screen(string token)
    {
        // The wizard is a bash script; on Windows "bash" may be WSL, which cannot use these paths. CI runs it on Linux.
        if (OperatingSystem.IsWindows())
            return;

        var root = Directory.CreateTempSubdirectory("sailfold-wizard-");
        try
        {
            var scripts = root.CreateSubdirectory("scripts").FullName;
            var bin = root.CreateSubdirectory("bin").FullName;
            var wizard = Path.Combine(scripts, "setup-bitwarden-secrets-manager.sh");
            File.Copy(
                Path.Combine(TestRepository.Root(), "scripts", "setup-bitwarden-secrets-manager.sh"),
                wizard
            );
            var persisted = Path.Combine(root.FullName, "persisted");
            foreach (var tool in new[] { "dotnet", "powershell.exe", "wslview", "bws" })
            {
                var path = Path.Combine(bin, tool);
                File.WriteAllText(
                    path,
                    tool == "bws"
                        // The wizard prints the version, so only "secret get" may answer with the value.
                        ? $"#!/bin/sh\nif [ \"$1\" = --version ]; then echo 'bws 0.0.0'; else echo '{{\"value\":\"{SecretValue}\"}}'; fi\n"
                    // Records that it ran: setting the user variable to an empty value would delete it.
                    : tool == "powershell.exe" ? $"#!/bin/sh\n: > '{persisted}'\n"
                        : "#!/bin/sh\nexit 0\n"
                );
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            var start = new ProcessStartInfo("bash")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.ArgumentList.Add(wizard);
            start.Environment["PATH"] =
                bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
            start.Environment.Remove("BWS_ACCESS_TOKEN");

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            // Banner, organization, project, four secret ids, the token, then saving the ids.
            string[] answers = ["", "y", "", "id-1", "id-2", "id-3", "id-4", token, "y"];
            await process.StandardInput.WriteAsync(string.Join('\n', answers) + "\n");
            process.StandardInput.Close();
            await process.WaitForExitAsync();
            var shown = await output + await error;

            Assert.True(process.ExitCode == 0, $"The wizard exited with {process.ExitCode}: {shown}");
            Assert.Contains("Setup complete", shown);
            Assert.DoesNotContain(Token, shown);
            Assert.DoesNotContain(SecretValue, shown);
            var saved = File.ReadAllText(Path.Combine(root.FullName, ".env"));
            Assert.Contains("id-1", saved);
            Assert.DoesNotContain(Token, saved);
            Assert.Equal(token.Length > 0, File.Exists(persisted));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Database setup sends SQL, which can hold a password, on standard input and keeps passwords out of clipboard history.</summary>
    /// <param name="script">The script's file name.</param>
    [Theory]
    [InlineData("setup-pets-database.ps1")]
    [InlineData("setup-backup-role.ps1")]
    public void Database_setup_pipes_sql_and_sets_the_clipboard_without_history(string script)
    {
        var text = File.ReadAllText(Path.Combine(TestRepository.Root(), "scripts", script));

        Assert.Matches(@"\$[Ss]ql \| & \$psql ", text);
        Assert.DoesNotMatch(@"& \$psql [^\r\n]* -(c|tAc) ", text);
        Assert.Contains("Set-SailfoldSecretClipboard $c", text);
        Assert.DoesNotContain("Set-Clipboard -Value $", text);
    }
}
