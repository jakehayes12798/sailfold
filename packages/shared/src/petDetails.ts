import { GatewayError, object, rows } from "./client.ts";
import { field, parts, type View } from "./lensViews.ts";

export function petDetails(id: string): View {
  return {
    lens: "Pets",
    title: "Profile and care",
    tool: "get_pet_record",
    args: { petId: id, full: true },
    project: (data) => {
      const record = object(data);
      const profile = object(record.profile);
      if (field(profile.id).toLowerCase() !== id)
        throw new GatewayError(
          "The gateway returned a record for a different pet or an older record format. Go back to Household pets and reopen the selected pet.",
        );
      const visits = rows(record.visits);
      const vaccinations = rows(record.vaccinations);
      const measurements = rows(record.latestMeasurements);
      const birthDate = field(profile.BirthDate);
      const photos = (kind: string, record: Record<string, unknown>) =>
        field(record.Id) ? { photos: { kind, recordId: field(record.Id) } } : {};
      return [
        {
          title: field(profile.name, "Pet profile"),
          detail: parts(
            profile.Species,
            profile.Breed,
            profile.Sex,
            profile.Color,
            profile.Status,
            birthDate ? "Born " + birthDate : "",
          ),
          photos: { kind: "pet", recordId: id },
        },
        ...visits.slice(0, 5).map((visit) => ({
          title: "Visit · " + field(visit.Date, "Date unavailable"),
          detail: parts(visit.Clinic, visit.Reason, visit.Summary),
          ...photos("visit", visit),
        })),
        ...vaccinations.slice(0, 5).map((vaccine) => {
          const due = field(vaccine.NextDueOn);
          return {
            title: "Vaccination · " + field(vaccine.Vaccine, "Vaccination"),
            detail: parts(vaccine.AdministeredOn, due ? "Next due " + due : ""),
            ...photos("vaccination", vaccine),
          };
        }),
        ...measurements.map((measurement) => ({
          title: "Measurement · " + field(measurement.Kind, "Recorded value"),
          detail: field(measurement.ObservedOn),
          value:
            typeof measurement.Value === "number"
              ? parts(measurement.Value.toLocaleString(), measurement.Unit)
              : "",
          ...photos("measurement", measurement),
        })),
        ...(visits.length || vaccinations.length || measurements.length
          ? []
          : [{ title: "No care records yet", detail: "Visits, vaccinations, and measurements will appear here when recorded." }]),
      ];
    },
  };
}
