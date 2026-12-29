namespace Sailfold.Data;

/// <summary>
/// Lets photos be attached to a call recording. They follow the recording: whoever may play it sees them, and only whoever may
/// manage it (the person or a guardian; the household for a pet) may add, caption or remove them.
/// </summary>
/// <param name="recordings">Decides who may play and manage a recording.</param>
public sealed class CallRecordingAttachmentTargets(CallRecordingService recordings)
    : IAttachmentTargets
{
    /// <summary>The kind for a photo attached to a call recording.</summary>
    public const string Kind = "call_recording";

    /// <inheritdoc />
    public IReadOnlyCollection<string> Kinds { get; } = [Kind];

    /// <inheritdoc />
    public async Task<AttachmentTarget?> FindAsync(string kind, Guid recordId) =>
        await recordings.AttachmentAccessAsync(recordId) is { } found
            ? new AttachmentTarget(CallRecordingService.Domain, Kind, recordId, found.SubjectId)
            : null;

    /// <inheritdoc />
    public async Task<AttachmentTarget?> DescribeForAccessLogAsync(string kind, Guid recordId) =>
        await recordings.SubjectIdForAccessLogAsync(recordId) is { } subjectId
            ? new AttachmentTarget(CallRecordingService.Domain, Kind, recordId, subjectId)
            : null;

    /// <inheritdoc />
    public async Task<bool> CanChangeAsync(AttachmentTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return await recordings.AttachmentAccessAsync(target.RecordId) is { CanManage: true };
    }
}
