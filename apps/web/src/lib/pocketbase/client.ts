import PocketBase from "pocketbase";
import { PB_SUPERUSER_EMAIL, PB_SUPERUSER_PASSWORD, PB_URL } from "../env/server";
import { AppError, normalizePocketBaseError } from "../errors";
import type { TypedPocketBase } from "./generated";

export function createPocketBaseClient(): TypedPocketBase {
  const client = new PocketBase(PB_URL) as TypedPocketBase;
  client.autoCancellation(false);
  return client;
}

export async function createPrivilegedPocketBaseClient(): Promise<TypedPocketBase> {
  if (!PB_SUPERUSER_EMAIL || !PB_SUPERUSER_PASSWORD) {
    throw new AppError("not_configured", "إعدادات المشرف العام غير مكتملة على الخادم.", {
      status: 500,
    });
  }

  const client = createPocketBaseClient();
  try {
    await client
      .collection("_superusers")
      .authWithPassword(PB_SUPERUSER_EMAIL, PB_SUPERUSER_PASSWORD);
    return client;
  } catch (error) {
    throw normalizePocketBaseError(error);
  }
}
