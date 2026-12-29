export interface UserUpdate{
    oldUserName: string;
    userName: string;
    oldEmail: string;
    email: string;
    preserveProfileName?: boolean;
    firstName: string;
    lastName: string;
    role: string;
}