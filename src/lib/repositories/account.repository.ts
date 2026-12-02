import type { UsersResponse } from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type { TypedPocketBase } from "../pocketbase/generated";
import { createPrivilegedPocketBaseClient } from "../pocketbase/client";
import { AuthRepository } from "./auth.repository";
import { AppError, normalizePocketBaseError } from "../errors";

export class AccountRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async deleteLearnerAccount(
    userId: string,
    email: string,
    password: string,
  ): Promise<void> {
    const auth = new AuthRepository(this.client);
    const verified = await auth.signIn(email, password);
    if (verified.record.id !== userId) {
      throw new AppError("forbidden", "ليس لديك صلاحية لحذف هذا الحساب.", { status: 403 });
    }

    const privileged = await createPrivilegedPocketBaseClient();
    try {
      await privileged.collection(Collections.Users).delete(userId);
    } catch (error) {
      throw normalizePocketBaseError(error);
    } finally {
      privileged.authStore.clear();
    }
  }

  async getLearner(userId: string): Promise<UsersResponse> {
    try {
      return await this.client.collection(Collections.Users).getOne<UsersResponse>(userId);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
