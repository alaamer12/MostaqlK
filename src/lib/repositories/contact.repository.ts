import type { ContactMessagesResponse } from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type { TypedPocketBase } from "../pocketbase/generated";
import type { ContactInput } from "../validation/schemas";
import { normalizePocketBaseError } from "../errors";

export class ContactRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async create(input: ContactInput): Promise<ContactMessagesResponse> {
    try {
      return await this.client.collection(Collections.ContactMessages).create<ContactMessagesResponse>({
        name: input.name,
        email: input.email,
        reason: input.reason,
        subject: input.subject,
        message: input.message,
        status: "new",
        locale: "ar",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
