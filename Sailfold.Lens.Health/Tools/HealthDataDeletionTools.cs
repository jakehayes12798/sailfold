using System.ComponentModel;
using Sailfold.Core.Tools;
using Sailfold.Lens.Health.Services;
using ModelContextProtocol.Server;

namespace Sailfold.Lens.Health.Tools;

public partial class HealthTools
{
    /// <summary>Previews, or after confirmation performs, deletion of everything the Health Lens stores about a person.</summary>
    /// <param name="person"><c>me</c>, or the name of a child the caller is guardian of.</param>
    /// <param name="confirm">False previews; true deletes what was previewed.</param>
    /// <param name="previewCode">The <c>previewCode</c> returned by the preview.</param>
    /// <returns>The preview, or the outcome, as JSON.</returns>
    [
        McpServerTool(Name = HealthDataDeletionService.ToolName, Destructive = true),
        Description(
            "Permanently deletes ALL health data stored about one person: records and history, claims, imported documents and their files, photos and videos attached to health records, shares, live-feed connections and reminders. person is 'me' or the name of your child (guardians only). Call first without confirm: nothing changes and you get counts, what is kept and a previewCode. Show all of it to the person and get their explicit yes, then call again with confirm=true and that previewCode. It cannot be undone."
        )
    ]
    public Task<string> DeleteHealthData(
        string person,
        bool confirm = false,
        string? previewCode = null
    ) => ToolErrors.RunAsync(HealthDataDeletionService.ToolName, async () =>
        {
            if (deletion is null)
                throw new ToolException(
                    "Deleting health data is not available on this server. Ask the household administrator to check the Health Lens setup."
                );
            if (string.IsNullOrWhiteSpace(person))
                throw new ArgumentException(
                    "Say whose data to delete: person 'me', or your child's name."
                );
            var (subject, _) = await access.ResolveAsync(
                person,
                HealthDataDeletionService.ToolName
            );
            if (confirm)
                return Ser(await deletion.DeleteAsync(subject.Id, previewCode));
            var preview = await deletion.PreviewAsync(subject.Id);
            return Ser(
                new
                {
                    deleted = false,
                    preview.Person,
                    willDelete = preview.Counts,
                    preview.CallRecordingsKept,
                    preview.FilesAwaitingRemoval,
                    previewCode = preview.Code,
                    kept = HealthDataDeletionService.KeptStatement,
                    next = preview.Counts.Any || preview.FilesAwaitingRemoval > 0
                        ? "Nothing was changed. Show this to the person; only after they explicitly confirm, call again with confirm=true and this previewCode."
                        : "Nothing is stored for this person, so there is nothing to delete.",
                }
            );
        });
}
