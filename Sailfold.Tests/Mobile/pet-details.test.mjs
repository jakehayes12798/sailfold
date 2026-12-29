import assert from "node:assert/strict";
import { test } from "node:test";
import { mount, screen } from "./screen.mjs";
import { back, destination, follow, initial, petRoute } from "../../mobile/src/navigation.ts";
import { petDetails } from "../../packages/shared/src/petDetails.ts";
import { questions } from "../../packages/shared/src/questions.ts";

const first = "11111111-1111-4111-8111-111111111111";
const second = "22222222-2222-4222-8222-222222222222";
const pets = [
  { id: first, name: "Fixture cat", species: "Cat" },
  { id: second, name: "Fixture dog", species: "Dog" },
  { name: "Fixture without stable ID" },
];
const record = (pet, value) => ({
  profile: pet,
  visits: [{ date: "2030-01-01", clinic: "Fixture care" }],
  vaccinations: [{ vaccine: "Fixture vaccination", administeredOn: "2030-01-01" }],
  latestMeasurements: [{ kind: "weight", value: value, unit: "kg" }],
});

test("authorized pet list actions select distinct detail pages and preserve the Back route", async () => {
  const Lenses = screen("Lenses", { "./Handoff": { Handoff: "Handoff" } });
  let route = follow(initial, "Lenses", "Pets");
  const gateway = { has: (tool) => ["list_pets", "get_pet_record"].includes(tool) };
  const open = (tab, detail) => { route = follow(route, tab, detail); };
  const props = { gateway, detail: "Pets", open };

  const view = await mount(Lenses, props);
  try {
    view.find("Pets")[0].open(first);
    assert.equal(destination(route), "Pet details");
    await view.update({ ...props, detail: route.detail.Lenses });
    assert.equal(view.find("PetPage")[0].petId, first);
    const catRead = petDetails(first);
    assert.deepEqual(catRead.args, { petId: first, full: true });
    const catRows = catRead.project(record(pets[0], 0));
    assert.equal(catRows[0].title, "Fixture cat");
    assert.match(catRows[1].detail, /Fixture care/);
    assert.match(catRows[2].title, /Fixture vaccination/);
    assert.equal(catRows[3].value, "0 · kg");
    assert.throws(() => catRead.project(record(pets[1], 10)), /different pet/);

    await view.press("Ask about this pet");
    assert.deepEqual(questions(gateway, route.detail.Ask)[0].args, { petId: first, full: true });
    route = back(route);
    route = back(route);
    assert.equal(route.detail.Lenses, "Pets");

    await view.update(props);
    view.find("Pets")[0].open(second);
    await view.update({ ...props, detail: route.detail.Lenses });
    assert.equal(view.find("PetPage")[0].petId, second);
    const dogRead = petDetails(second);
    assert.deepEqual(dogRead.args, { petId: second, full: true });
    assert.equal(dogRead.project(record(pets[1], 10))[3].value, "10 · kg");
    assert.throws(() => dogRead.project(record(pets[0], 0)), /different pet/);
  } finally {
    await view.close();
  }
});

test("missing gateway record access blocks pet details and scoped Ask", async () => {
  const Lenses = screen("Lenses", { "./Handoff": { Handoff: "Handoff" } });
  const gateway = { has: (tool) => tool === "list_pets" };
  const props = { gateway, detail: "Pets", open() {} };
  const view = await mount(Lenses, props);
  try {
    assert.equal(view.find("Pets").length, 1);
    await view.update({ ...props, detail: petRoute(first) });
    assert.equal(view.find("PetPage").length, 0);
    assert.match(view.find("Label")[0].children, /unavailable with your current access/);
    assert.deepEqual(questions(gateway, petRoute(first)), []);
  } finally {
    await view.close();
  }

  assert.equal(petDetails(first).project({
    profile: pets[0], visits: [], vaccinations: [], latestMeasurements: [],
  })[1].title, "No care records yet");
  assert.equal(petRoute("not-an-id"), undefined);
});
