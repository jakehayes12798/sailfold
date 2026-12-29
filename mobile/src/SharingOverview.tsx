import React from "react";
import { sharingViews } from "@sailfold/shared/dashboard";
import type { Gateway } from "./gateway";
import { Results } from "./Results";
import { Label } from "./ui";

export function SharingOverview({ gateway }: { gateway: Gateway }) {
  const views = sharingViews(gateway);
  if (!views.length)
    return (
      <Label>
        Sharing information is unavailable. Ask your home server operator to check your permissions.
      </Label>
    );
  return (
    <>
      {views.map((view) => (
        <Results key={view.tool} gateway={gateway} {...view} />
      ))}
    </>
  );
}
