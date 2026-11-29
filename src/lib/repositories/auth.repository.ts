import type { RecordAuthResponse } from "pocketbase";
import type {
  StaffResponse,
  UsersResponse,
  TypedPocketBase,
} from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import { normalizePocketBaseError } from "../errors";

export interface SignUpInput {
  displayName: string;
  email: string;
  password: string;
}

export type LearnerAuth = RecordAuthResponse<UsersResponse>;
export type StaffAuth = RecordAuthResponse<StaffResponse>;

export class AuthRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async signIn(email: string, password: string): Promise<LearnerAuth> {
    try {
      return await this.client.collection(Collections.Users).authWithPassword<UsersResponse>(
        email,
        password,
      );
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async signInStaff(email: string, password: string): Promise<StaffAuth> {
    try {
      return await this.client.collection(Collections.Staff).authWithPassword<StaffResponse>(
        email,
        password,
      );
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async signUp(input: SignUpInput): Promise<LearnerAuth> {
    try {
      await this.client.collection(Collections.Users).create<UsersResponse>({
        displayName: input.displayName,
        email: input.email,
        password: input.password,
        passwordConfirm: input.password,
        emailVisibility: false,
        verified: false,
      });
      return await this.signIn(input.email, input.password);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async refreshLearner(): Promise<LearnerAuth> {
    try {
      return await this.client.collection(Collections.Users).authRefresh<UsersResponse>();
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async refreshStaff(): Promise<StaffAuth> {
    try {
      return await this.client.collection(Collections.Staff).authRefresh<StaffResponse>();
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async updateDisplayName(userId: string, displayName: string): Promise<UsersResponse> {
    try {
      return await this.client.collection(Collections.Users).update<UsersResponse>(userId, {
        displayName,
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async changePassword(
    userId: string,
    currentPassword: string,
    newPassword: string,
  ): Promise<UsersResponse> {
    try {
      return await this.client.collection(Collections.Users).update<UsersResponse>(userId, {
        oldPassword: currentPassword,
        password: newPassword,
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
