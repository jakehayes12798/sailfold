namespace Sailfold.Gateway;

/// <summary>What a Health Connect upload did.</summary>
/// <param name="IngestRunId">The Health Lens import run.</param>
/// <param name="Added">Observations stored for the first time.</param>
/// <param name="Updated">Observations whose values changed.</param>
/// <param name="Skipped">Observations already stored unchanged.</param>
/// <param name="Rejected">Always zero: a batch with an invalid observation is refused whole.</param>
internal sealed record HealthConnectReceipt(Guid IngestRunId, int Added, int Updated, int Skipped, int Rejected);

/// <summary>What an app usage upload did.</summary>
/// <param name="Added">Days stored for the first time.</param>
/// <param name="Updated">Days whose figures changed.</param>
/// <param name="Skipped">Days already stored unchanged or with newer figures.</param>
/// <param name="Rejected">Always zero: a batch with an invalid day is refused whole.</param>
internal sealed record UsageReceipt(int Added, int Updated, int Skipped, int Rejected);

/// <summary>What this phone session may do with call recordings.</summary>
/// <param name="Upload">Whether it may upload a recording.</param>
/// <param name="Playback">Whether recordings can be played.</param>
internal sealed record RecordingCapabilities(bool Upload, bool Playback);

/// <summary>A recording held for review; nothing is stored until it is confirmed.</summary>
/// <param name="DraftId">The preview to confirm or discard.</param>
/// <param name="ExpiresAt">When the preview is dropped.</param>
/// <param name="SubjectId">The person or pet the recording is about.</param>
/// <param name="Subject">That subject's name.</param>
/// <param name="Counterparty">Who the call was with, when supplied.</param>
/// <param name="FileName">The shared file's name.</param>
/// <param name="ContentType">The format detected from the audio.</param>
/// <param name="SizeBytes">The file's size.</param>
/// <param name="DurationSeconds">The length, when the audio header gives one.</param>
/// <param name="ConsentReminder">A reminder about recording consent.</param>
internal sealed record RecordingPreview(
    Guid DraftId,
    DateTimeOffset ExpiresAt,
    Guid SubjectId,
    string Subject,
    string? Counterparty,
    string FileName,
    string ContentType,
    long SizeBytes,
    int? DurationSeconds,
    string ConsentReminder
);

/// <summary>Whether local chat is available.</summary>
/// <param name="Enabled">Whether questions are answered.</param>
/// <param name="Problem">What is wrong with the settings, when they were set and refused.</param>
internal sealed record ChatStatus(bool Enabled, string? Problem);

/// <summary>A question for local chat.</summary>
/// <param name="Question">The question, 1 to <see cref="LocalChat.MaxQuestionChars">MaxQuestionChars</see> characters.</param>
internal sealed record ChatQuestion(string Question);

/// <summary>A pet care share's private credential, taken from the part of its link after <c>#</c>.</summary>
/// <param name="Credential">The credential.</param>
internal sealed record PetCareRead(string Credential);

/// <summary>Whether browser notifications are set up.</summary>
/// <param name="Available">Whether a browser can subscribe.</param>
/// <param name="PublicKey">The VAPID public key to subscribe with, when available.</param>
internal sealed record WebPushStatus(bool Available, string? PublicKey);

/// <summary>The outcome of a subscription.</summary>
/// <param name="Enrolled">Whether this browser now receives the member's notifications.</param>
internal sealed record WebPushEnrollment(bool Enrolled);

/// <summary>The outcome of a removal.</summary>
/// <param name="Removed">Subscriptions removed.</param>
internal sealed record WebPushRemoved(int Removed);

/// <summary>Where the administrator opens the database explorer.</summary>
/// <param name="Here">Whether this address is the admin address.</param>
/// <param name="Url">The explorer's address.</param>
internal sealed record WebAdminLink(bool Here, string Url);

/// <summary>The browser's sign-in state. Members after <c>signedIn</c> are present only when they apply.</summary>
/// <param name="Configured">Whether web sign-in is set up on this Gateway.</param>
/// <param name="SignedIn">Whether this browser is signed in.</param>
/// <param name="SignInAt">On the admin address when signed out: where to sign in.</param>
/// <param name="Access">The member's access, <c>read</c> or <c>write</c>.</param>
/// <param name="Name">The member's name.</param>
/// <param name="Member">An opaque, stable identifier of the member.</param>
/// <param name="CsrfToken">The value to send in the <c>GuardianEye-CSRF</c> header of changes.</param>
/// <param name="AdminSite">Whether this address is the admin address.</param>
/// <param name="Admin">The explorer link, or null for a member who is not an administrator.</param>
internal sealed record WebSessionState(
    bool Configured,
    bool SignedIn,
    string? SignInAt = null,
    string? Access = null,
    string? Name = null,
    string? Member = null,
    string? CsrfToken = null,
    bool? AdminSite = null,
    WebAdminLink? Admin = null
);

/// <summary>Where the browser goes to finish signing out.</summary>
/// <param name="Redirect">The address.</param>
internal sealed record SignOutResult(string Redirect);
