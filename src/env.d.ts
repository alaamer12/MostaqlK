/// <reference path="../.astro/types.d.ts" />
/// <reference types="astro/client" />

declare namespace App {
  interface Locals {
    session: import("./lib/session/session").SessionFact;
    nonce: string;
    pb: import("./lib/pocketbase/generated").TypedPocketBase;
  }
}
