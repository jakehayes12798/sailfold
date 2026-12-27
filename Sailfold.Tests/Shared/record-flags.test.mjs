import { test } from "node:test";
import assert from "node:assert/strict";
import { views } from "../../packages/shared/src/lensViews.ts";
import { matchesResult } from "../../packages/shared/src/query.ts";

const recent = views.find((view) => view.tool === "search_health_records");
const row = (fields) =>
  recent.project({
    records: [{ display: "Synthetic record", status: "current", retracted: false, didNotHappen: false, ...fields }],
  })[0];
const retracted = { retracted: true };
const undone = { didNotHappen: true };

test("a record that is not a fact says why instead of its claim status", () => {
  for (const [fields, label] of [
    [{ ...retracted, type: "AllergyIntolerance", verificationStatus: "refuted" }, "Refuted: not true"],
    [{ ...retracted, type: "Condition", verificationStatus: "entered-in-error" }, "Entered in error"],
    [{ ...retracted, type: "Observation", fhirStatus: "entered-in-error" }, "Entered in error"],
    [{ ...undone, type: "DocumentReference", fhirStatus: "current" }, "Entered in error"],
    [{ ...undone, type: "Procedure", fhirStatus: "not-done" }, "Not done"],
    [{ ...undone, type: "MedicationStatement", fhirStatus: "not-taken" }, "Not taken"],
    [{ ...undone, type: "Encounter", fhirStatus: "cancelled" }, "Cancelled"],
    [{ ...undone, type: "Appointment", fhirStatus: "noshow" }, "Missed"],
    [{ ...undone, type: "MedicationRequest", fhirStatus: "draft" }, "Draft: never issued"],
    [{ ...undone, type: "MedicationRequest", fhirStatus: "active" }, "Told not to take"],
    [{ ...undone, type: "Immunization" }, "Did not happen"],
  ]) {
    const shown = row(fields);
    assert.equal(shown.value, label, JSON.stringify(fields));
    assert.equal(shown.flagged, true, label);
    assert.equal(matchesResult(shown, label.toUpperCase()), true, label);
  }
});

test("any other record keeps its claim status, a stopped medication included", () => {
  for (const fields of [
    { type: "MedicationRequest", fhirStatus: "stopped" },
    { type: "Condition", verificationStatus: "confirmed" },
    { type: "Observation", retracted: undefined, didNotHappen: undefined },
  ]) {
    const shown = row(fields);
    assert.equal(shown.value, "current");
    assert.equal(shown.flagged, false);
  }
});
