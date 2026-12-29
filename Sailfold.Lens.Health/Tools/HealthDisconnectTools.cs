using System.ComponentModel;
using Sailfold.Core.Tools;
using Sailfold.Lens.Health.Services;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Health.Tools;

public partial class HealthTools
{
    /// <summary>Previews, or after confirmation performs, the disconnection of one health system connection.</summary>
    /// <param name="person"><c>me</c>, or the name of a child the caller is guardian of.</param>
    /// <param name="provider">The connected provider's exact name or id.</param>
    /// <param name="confirm">False previews; true disconnects what was previewed.</param>
    /// <param name="previewCode">The <c>previewCode</c> returned by the preview.</param>
    /// <returns>The preview, or the outcome, as JSON.</returns>
    [
        McpServerTool(Name = HealthConnectionDisconnectService.ToolName, Destructive = true),
        Description(
            "Disconnects ONE person's connection to ONE health system and destroys its saved sign-in, for a wrong or stuck connection. Imported records, documents, reminders, the provider and history are kept, and other connections are unaffected. person is 'me' or the name of your child (guardians only); provider is the provider's exact name or id from list_health_providers. Call first without confirm: nothing changes and you get the effect and a previewCode. Show it to the person and get their explicit yes, then call again with confirm=true and that previewCode. Also tell them to revoke access in the patient portal."
        )
    ]
    public Task<string> DisconnectHealthConnection(
        string person,
        string provider,
        bool confirm = false,
        string? previewCode = null
    ) => ToolErrors.RunAsync(HealthConnectionDisconnectService.ToolName, async () =>
        {
            if (disconnection is null)
                throw new ToolException(
                    "Disconnecting a health system is not available on this server. Ask the household administrator to check the Health Lens setup."
                );
            if (string.IsNullOrWhiteSpace(person))
                throw new ArgumentException(
                    "Say whose connection to disconnect: person 'me', or your child's name."
                );
            var (subject, _) = await access.ResolveAsync(
                person,
                HealthConnectionDisconnectService.ToolName
            );
            if (confirm)
                return Ser(await disconnection.DisconnectAsync(subject.Id, provider, previewCode));
            var preview = await disconnection.PreviewAsync(subject.Id, provider);
            if (preview is null)
                return Ser(
                    new
                    {
                        disconnected = false,
                        next = "That person has no connection to that provider, so there is nothing to disconnect. list_health_providers shows the current connections.",
                    }
                );
            return Ser(
                new
                {
                    disconnected = false,
                    preview.ConnectionId,
                    preview.Person,
                    preview.Provider,
                    preview.Status,
                    preview.ConnectedAt,
                    preview.LastSyncedAt,
                    effect = HealthConnectionDisconnectService.Effect,
                    previewCode = preview.Code,
                    next = "Nothing was changed. Show this to the person; only after they explicitly confirm, call again with confirm=true and this previewCode.",
                }
            );
        });
}
