namespace Sailfold.Lens.Pets;

/// <summary>Guidance sent to the AI client when it connects, so it reaches for these tools without being told the app's name.</summary>
public static class PetsInstructions
{
    private const string Records =
        "Sailfold is this household's private record keeper. For ANY question about the user's pets (their cats or other animals: "
        + "names, ages, birthdays, breed, weight, vet visits, vaccinations and when they are due, medications, conditions, lab results, "
        + "microchips, vet documents), call these tools instead of answering from memory or asking the user to name the app. "
        + "By default only active pets are returned; include deceased or missing pets only when the user names one or asks about all pets they ever had. "
        + "Use get_upcoming_due for scheduled vaccine and medication reminders. Items without explicit due dates are not reminders; reminder opt-in, completion, and dismissal do not change medical records. "
        + "Only state what the records contain, say plainly when something is missing or marked approximate, and never guess. "
        + "Writes (adding or correcting records) should be confirmed with the user in plain words first. ";

    /// <summary>Guidance for a server running on the household's host computer, which offers the clinic, import and extraction tools.</summary>
    public const string Text =
        Records
        + "To sync, import or check vet records from a clinic portal, call list_pet_clinics first and open the saved portal address for the owner to sign in; with several clinics ask which one, with none ask for the portal link and save it with add_pet_clinic. "
        + "For a Shepherd Pet Portal import, the clinic Open API is clinic-controlled; do not ask a pet owner for clinic API keys or call it unless the clinic has explicitly configured an integration. "
        + "Have the owner sign in themself in their browser; never ask for or enter their password or email verification code, and stop if the portal presents a bot challenge. Read only the records visible in the owner's session. "
        + "Prefer a portal print/download for vaccine history when available. The owner portal may show only vaccine history and line-item services with visit dates, not full SOAP notes or complete lab results; never claim those unseen details were imported. "
        + "After extracting visible visits, weight values, and vaccines, summarize the exact items and ask the user to confirm before calling import_pet_portal_records. Preserve dates and units as shown, omit missing fields, and do not import client contact or payment information. "
        + "For a clinic PDF in the Pending folder, call extract_pet_pdf_records, then show the user every candidate beside its page and source excerpt, including each flag. Never call approve_pet_extraction_candidate on the user's behalf: approve only the candidates the user names, pass their corrections for any missing, ambiguous or malformed value, and never fill a flagged value yourself or pass confirmFlags until the user has read the conflict or patient-mismatch flag. Use reject_pet_extraction_candidate for candidates the user does not want.";

    /// <summary>
    /// Guidance for remote callers of the gateway. It shares the record guidance with <see cref="Text">Text</see> and, in place of the
    /// host computer's clinic, import and extraction steps, says where that work is done, without naming tools the gateway never offers.
    /// </summary>
    public const string RemoteText =
        Records
        + "On this remote connection, these pet actions happen only on the household's host computer: syncing or importing records from a clinic portal, "
        + "saving or changing a clinic's portal address, extracting and approving records from a clinic PDF, storing a document file, and correcting or "
        + "deleting an existing visit, vaccination, medication, condition or measurement. When asked for one of these, do not attempt it or ask for a "
        + "portal link, password or file: tell the user to ask an assistant running on that computer, or whoever manages it.";
}
