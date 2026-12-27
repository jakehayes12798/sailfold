using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>Lists, shows, captions and removes attached photos and videos. There is no tool to add one (docs/mcp-tools.md).</summary>
/// <param name="store">The attachment store.</param>
/// <param name="options">The public address used in links.</param>
[McpServerToolType]
public sealed class AttachmentTools(AttachmentStore store, GatewayOptions options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>Lists attached photos and videos without their content.</summary>
    /// <param name="subjectId">A pet id, for everything attached to the pet, its records and recordings.</param>
    /// <param name="recordId">A record id, for one record's photos.</param>
    /// <param name="person">A person's name or <c>me</c>, for everything attached to them that the caller may see.</param>
    /// <returns>Details and a link for each.</returns>
    [
        McpServerTool(Name = "list_attachments", ReadOnly = true),
        Description(
            "Lists the photos and videos attached to a pet, a pet record, a health record or a call recording, and the profile photo of a pet or person (kind 'profile'): file name, media type, caption, what each is attached to and a link to view or play it. No content is returned; use get_attachment for one photo the user asks about."
        )
    ]
    public Task<string> ListAsync(
        [Description("A pet id from list_pets: the pet's profile photo and everything attached to it and its records and recordings")]
            Guid? subjectId = null,
        [Description("A record id from get_pet_record, search_health_records or list_call_recordings: only that record's photos and videos")]
            Guid? recordId = null,
        [Description("A person's name, or 'me': that person's profile photo and the photos on their health records and recordings, as far as you may see them")]
            string? person = null
    ) => ToolErrors.RunAsync("list_attachments", async () =>
            JsonSerializer.Serialize(
                (
                    await store.ListAsync(
                        string.IsNullOrWhiteSpace(person) ? subjectId : await store.FindPersonAsync(person),
                        recordId
                    )
                ).Select(Described),
                Json
            )
        );

    /// <summary>Returns one photo so the assistant can look at it. A video is described and linked, never sent.</summary>
    /// <param name="attachmentId">The id from <c>list_attachments</c>.</param>
    /// <returns>The details and link, then the image when it can be shown.</returns>
    [
        McpServerTool(Name = "get_attachment", ReadOnly = true),
        Description(
            "Returns ONE attached photo's details, link and image, or a video's details and link only (video content is never sent). Call it only when the user asks about that particular item, never to look through several. A photo's image is sent to the AI service."
        )
    ]
    public Task<IEnumerable<ContentBlock>> GetAsync(Guid attachmentId) =>
        ToolErrors.RunAsync<IEnumerable<ContentBlock>>("get_attachment", async () =>
        {
            var found = await store.FindAsync(attachmentId) ?? throw Missing(attachmentId);
            if (AttachmentStore.IsVideo(found.ContentType))
            {
                var described = JsonSerializer.Serialize(
                    new { attachment = Described(found), video = "Not sent: assistants receive no video content. Open the link to play it." },
                    Json
                );
                return [new TextContentBlock { Text = described }];
            }
            var content = await store.ReadAsync(attachmentId) ?? throw Missing(attachmentId);
            var preview = AttachmentPreview.For(content.Bytes, content.Attachment.ContentType);
            var text = JsonSerializer.Serialize(
                new
                {
                    attachment = Described(content.Attachment),
                    image = preview.Note,
                },
                Json
            );
            var blocks = new List<ContentBlock> { new TextContentBlock { Text = text } };
            if (preview.Bytes is { } bytes)
                blocks.Add(ImageContentBlock.FromBytes(bytes, preview.ContentType!));
            return blocks;
        });

    /// <summary>Sets or clears a photo's or video's caption.</summary>
    /// <param name="attachmentId">The id from <c>list_attachments</c>.</param>
    /// <param name="caption">The new caption; omit to clear it.</param>
    /// <returns>The updated details.</returns>
    [
        McpServerTool(Name = "set_attachment_caption"),
        Description(
            "Sets or clears the caption of one attached photo or video (at most 500 characters). Confirm the item and the words with the user first."
        )
    ]
    public Task<string> SetCaptionAsync(Guid attachmentId, string? caption = null) =>
        ToolErrors.RunAsync("set_attachment_caption", async () =>
            JsonSerializer.Serialize(
                Described(await store.CaptionAsync(attachmentId, caption)),
                Json
            )
        );

    /// <summary>Removes a photo or video from GuardianEye.</summary>
    /// <param name="attachmentId">The id from <c>list_attachments</c>.</param>
    /// <returns>What was removed.</returns>
    [
        McpServerTool(Name = "remove_attachment", Destructive = true),
        Description(
            "Removes one attached photo or video and Sailfold's copy of it. The file on the member's phone or computer is not touched, and an off-site backup made earlier may still hold it. Confirm the exact item with the user first."
        )
    ]
    public Task<string> RemoveAsync(Guid attachmentId) =>
        ToolErrors.RunAsync("remove_attachment", async () =>
            JsonSerializer.Serialize(
                new { removed = Described(await store.RemoveAsync(attachmentId)) },
                Json
            )
        );

    private static ToolException Missing(Guid id) =>
        new($"Attachment {id} does not exist or is not available to you. Use list_attachments to see the current ones.");

    private object Described(AttachmentDetails a) =>
        new
        {
            a.Id,
            a.SubjectId,
            a.Kind,
            a.RecordId,
            a.FileName,
            a.ContentType,
            a.SizeBytes,
            a.Caption,
            a.AddedAt,
            link = $"{options.PublicUrl.TrimEnd('/')}/attachments/{a.Id}/{(AttachmentStore.IsVideo(a.ContentType) ? "watch" : "view")}",
        };
}
