import { available } from "./lensViews.ts";
import { petDetails } from "./petDetails.ts";
import { petIdFromRoute } from "./routes.ts";
import type { GatewayClient } from "./client.ts";

const prompts: Record<string, string> = {
  get_health_reminders: "What care is due for me?",
  search_health_records: "What are my latest health records?",
  list_finance_accounts: "What are my latest balances?",
  get_upcoming_due: "What care is due for our pets?",
  list_pets: "Which pets are in our household?",
};
export function questions(
  gateway: Pick<GatewayClient, "has">,
  lens?: string,
  query = "",
) {
  const terms = query
    .toLowerCase()
    .split(/[^a-z0-9]+/)
    .filter(
      (word) =>
        word.length > 2 &&
        !["what", "are", "the", "for", "our", "show", "which", "have"].includes(
          word,
        ),
    );
  const selectedPet = petIdFromRoute(lens);
  if (selectedPet && !gateway.has("get_pet_record")) return [];
  const views = selectedPet ? [petDetails(selectedPet)] : available(gateway);
  return views.flatMap((view) => {
    const prompt = selectedPet
      ? "What care and measurements are recorded for this pet?"
      : prompts[view.tool];
    if (!prompt || (!selectedPet && lens && view.lens !== lens)) return [];
    const search = (prompt + " " + view.title + " " + view.lens).toLowerCase();
    return terms.every((term) => search.includes(term))
      ? [{ ...view, prompt }]
      : [];
  });
}
