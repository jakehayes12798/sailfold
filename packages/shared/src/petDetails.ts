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
          "Your home server returned a record for a different pet or an older record format. Go back to Household pets and reopen the selected pet.",
        );
      const visits = rows(record.visits);
      const vaccinations = rows(record.vaccinations);
      const measurements = rows(record.latestMeasurements);
      const birthDate = field(profile.birthDate);
      const photos = (kind: string, record: Record<string, unknown>) =>
        field(record.id) ? { photos: { kind, recordId: field(record.id) } } : {};
      return [
        {
          title: field(profile.name, "Pet profile"),
          detail: parts(
            profile.species,
            profile.breed,
            profile.sex,
            profile.color,
            profile.status,
            birthDate ? "Born " + birthDate : "",
          ),
          photos: { kind: "pet", recordId: id },
        },
        ...visits.slice(0, 5).map((visit) => ({
          title: "Visit · " + field(visit.date, "Date unavailable"),
          detail: parts(visit.clinic, visit.reason, visit.summary),
          ...photos("visit", visit),
        })),
        ...vaccinations.slice(0, 5).map((vaccine) => {
          const due = field(vaccine.nextDueOn);
          return {
            title: "Vaccination · " + field(vaccine.vaccine, "Vaccination"),
            detail: parts(vaccine.administeredOn, due ? "Next due " + due : ""),
            ...photos("vaccination", vaccine),
          };
        }),
        ...measurements.map((measurement) => ({
          title: "Measurement · " + field(measurement.kind, "Recorded value"),
          detail: field(measurement.observedOn),
          value:
            typeof measurement.value === "number"
              ? parts(measurement.value.toLocaleString(), measurement.unit)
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
